using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;

namespace HotelManagementSystem.UnitTests.Architecture;

/// <summary>
/// Only <c>BookingRules</c> sets a booking's status or refund state, creates a booking, or writes a history row
/// (architecture 2.2). Exempt: <c>DataAccess/Setup</c>, which is another assembly.
/// </summary>
internal static class BookingStateRules
{
    private const string Rules = "BookingRules";

    private static readonly string[] Setters = ["set_Status", "set_RefundState"];

    public static IReadOnlyList<string> Violations(ArchUnitNET.Domain.Architecture architecture, string root)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in architecture.Types)
        {
            var area = FeatureRules.Area(type, root);
            if (area is null || IsRules(type, root))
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
}
