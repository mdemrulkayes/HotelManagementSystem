using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;

namespace HotelManagementSystem.UnitTests.Architecture;

/// <summary>
/// Only <c>BookingRules</c> sets a booking's status or refund state, creates a booking, or writes a history row
/// (architecture 2.2). Exempt: <c>DataAccess/Setup</c> (another assembly) and the old checkout, until it is deleted.
/// </summary>
internal static class BookingStateRules
{
    private const string Rules = "BookingRules";

    /// <summary>The old checkout, deleted when the guest pages stop using it (slice 4, task 4.4).</summary>
    private static readonly string[] Old = ["Bookings.RoomOrderMapping", "Bookings.VerifyOrderPayment", "Bookings.CreateOrder"];

    private static readonly string[] Setters = ["set_Status", "set_RefundState"];

    public static IReadOnlyList<string> Violations(ArchUnitNET.Domain.Architecture architecture, string root)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in architecture.Types)
        {
            var area = FeatureRules.Area(type, root);
            if (area is null || FeatureRules.IsOld(area) || IsRules(type, root) || IsOld(type, root))
                continue;

            foreach (var call in type.Dependencies.OfType<MethodCallDependency>())
            {
                var owner = call.TargetMember.DeclaringType.Name;
                var method = call.TargetMember.Name.Split('(')[0];
                if ((owner == "Booking" && Setters.Contains(method))
                    || (owner is "Booking" or "BookingStatusChange" && method == ".ctor"))
                    violations.Add($"{type.FullName} calls {owner}.{method}");
            }
        }

        return [.. violations];
    }

    private static bool IsRules(IType type, string root) =>
        type.FullName.StartsWith($"{root}.Shared.{Rules}", StringComparison.Ordinal);

    private static bool IsOld(IType type, string root) =>
        Old.Any(name => type.FullName.StartsWith($"{root}.{name}", StringComparison.Ordinal));
}
