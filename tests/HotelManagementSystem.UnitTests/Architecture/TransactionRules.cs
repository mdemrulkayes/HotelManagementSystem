using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Domain.Extensions;

namespace HotelManagementSystem.UnitTests.Architecture;

/// <summary>Only <c>RoomLock</c> begins a transaction in <c>Business</c> (architecture 2.2 and 6.2).</summary>
internal static class TransactionRules
{
    private const string Lock = "RoomLock";

    public static IReadOnlyList<string> Violations(ArchUnitNET.Domain.Architecture architecture, string root)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in architecture.Types)
        {
            var area = FeatureRules.Area(type, root);
            // The old repositories are exempt until they are deleted; the lock's own generated types are the lock.
            if (area is null || FeatureRules.IsOld(area) || IsLock(type, root))
                continue;

            foreach (var call in type.Dependencies.OfType<MethodCallDependency>())
            {
                var method = call.TargetMember.Name;
                if (method.StartsWith("BeginTransaction", StringComparison.Ordinal)
                    || method.StartsWith("UseTransaction", StringComparison.Ordinal)
                    || method.StartsWith("CreateExecutionStrategy", StringComparison.Ordinal))
                    violations.Add($"{type.FullName} calls {method}");
            }
        }

        return [.. violations];
    }

    private static bool IsLock(IType type, string root) =>
        type.FullName.StartsWith($"{root}.Shared.{Lock}", StringComparison.Ordinal);
}
