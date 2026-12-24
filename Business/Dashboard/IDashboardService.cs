using System;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Dashboard;

namespace Business.Dashboard;

public interface IDashboardService             // Admin
{
    /// <summary>
    /// Figures for the hotel (all when null) over the inclusive period. Without a period, the current month of each
    /// hotel's own date.
    /// </summary>
    Task<DashboardData> GetAsync(Actor a, int? hotelId, DateOnly? from, DateOnly? to, CancellationToken ct);
}
