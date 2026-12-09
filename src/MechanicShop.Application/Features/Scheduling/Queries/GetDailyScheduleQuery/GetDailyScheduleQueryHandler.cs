using MechanicShop.Application.Common.Interfaces;
using MechanicShop.Application.Features.Labors.Mappers;
using MechanicShop.Application.Features.RepairTasks.Mappers;
using MechanicShop.Application.Features.Scheduling.Dtos;
using MechanicShop.Domain.Common.Results;
using MechanicShop.Domain.Customers.Vehicles;
using MechanicShop.Domain.Workorders.Enums;

using MediatR;

using Microsoft.EntityFrameworkCore;

namespace MechanicShop.Application.Features.Scheduling.Queries.GetDailyScheduleQuery;

public class GetDailyScheduleQueryHandler(
    IAppDbContext context,
    TimeProvider datetime)
    : IRequestHandler<GetDailyScheduleQuery, Result<ScheduleDto>>
{
    private readonly IAppDbContext _context = context;
    private readonly TimeProvider _datetime = datetime;

    public async Task<Result<ScheduleDto>> Handle(GetDailyScheduleQuery query, CancellationToken ct)
    {
        var localStart = query.ScheduleDate.ToDateTime(TimeOnly.MinValue); // 24-9-2026 00:00:00
        var localEnd = localStart.AddDays(1);// 25-9-2026 00:00:00

        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, query.TimeZone); // 24-9-2026 00:00:00 UTC
        var utcEnd = TimeZoneInfo.ConvertTimeToUtc(localEnd, query.TimeZone); // 25-9-2026 00:00:00 UTC

        var workOrders = await _context.WorkOrders
            .Where(w =>
                w.StartAtUtc < utcEnd &&
                w.EndAtUtc > utcStart &&
                (query.LaborId == null || w.LaborId == query.LaborId))
            .Include(w => w.RepairTasks)
            .Include(w => w.Vehicle)
            .Include(w => w.Labor)
            .ToListAsync(ct);

        var now = TimeZoneInfo.ConvertTime(_datetime.GetUtcNow(), query.TimeZone); // 24-9-2026 10:00:00 UTC

        var result = new ScheduleDto
        {
            OnDate = query.ScheduleDate,  // 24-9-2026
            EndOfDay = localEnd < now, // // 25-9-2026 00:00:00 UTC < 24-9-2026 10:00:00 UTC => false
            Spots = []
        };

        foreach (var spot in Enum.GetValues<Spot>()) // A ,B ,C ,D
        {
            var current = localStart; // 24-9-2026 00:00:00
            var slots = new List<AvailabilitySlotDto>();

            // A: w01
            // startUtc 24-9-2026 08:00:00
            // endUtc 24-9-2026 08:30:00
            var woBySpot = workOrders 
                .Where(w => w.Spot == spot)
                .OrderBy(w => w.StartAtUtc)
                .ToList();


            while (current < localEnd)
            {
                // current: 24-9-2026 00:00:00
                // next: 24-9-2026 00:15:00
                var next = current.AddMinutes(15);
                var startUtc = TimeZoneInfo.ConvertTimeToUtc(current, query.TimeZone); // 24-9-2026 00:15:00 Utc
                var endUtc = TimeZoneInfo.ConvertTimeToUtc(next, query.TimeZone); // 24-9-2026 00:15:00 Utc

                var wo = woBySpot.FirstOrDefault(w =>
                    w.StartAtUtc < endUtc && w.EndAtUtc > startUtc);

                if (wo != null)
                {
                    if (!slots.Any(s => s.WorkOrderId == wo.Id))
                    {
                        slots.Add(new AvailabilitySlotDto
                        {
                            WorkOrderId = wo.Id,
                            Spot = spot,
                            StartAt = wo.StartAtUtc,
                            EndAt = wo.EndAtUtc,
                            Vehicle = FormatVehicleInfo(wo.Vehicle!),
                            Labor = wo.Labor!.ToDto(),
                            IsOccupied = true,
                            RepairTasks = [.. wo.RepairTasks.ToList().ConvertAll(rt => rt.ToDto())],
                            WorkOrderLocked = !wo.IsEditable,
                            State = wo.State,
                            IsAvailable = false
                        });
                    }
                }
                else
                {
                    slots.Add(new AvailabilitySlotDto
                    {
                        Spot = spot,
                        StartAt = startUtc,
                        EndAt = endUtc,
                        WorkOrderLocked = false,
                        IsAvailable = current >= now
                    });
                }

                current = next;
            }

            result.Spots.Add(new SpotDto
            {
                Spot = spot,
                Slots = slots
            });
        }

        return result;
    }

    private static string? FormatVehicleInfo(Vehicle vehicle) =>
        vehicle != null ? $"{vehicle.Make} | {vehicle.LicensePlate}" : null;
}