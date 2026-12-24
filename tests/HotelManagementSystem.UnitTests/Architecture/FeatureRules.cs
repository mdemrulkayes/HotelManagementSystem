using ArchUnitNET.Domain;

namespace HotelManagementSystem.UnitTests.Architecture;

/// <summary>The dependency table of architecture 2.2, over the features directly below a root namespace.</summary>
internal static class FeatureRules
{
    private const string Shared = "Shared";

    private static readonly string[] Features =
        ["Accounts", "Catalog", "Rooms", "Images", "Bookings", "Payments", "Reviews", "Dashboard"];

    /// <summary>The old repositories, exempt until they are deleted. No feature may use them.</summary>
    private static readonly string[] Old = ["Core", "Persistence"];

    /// <summary>What one feature may use of another: one interface and the types of its signatures.</summary>
    private static readonly (string From, string To, string Interface)[] Doors =
    [
        ("Bookings", "Payments", "IPaymentGateway"),
        ("Bookings", "Images", "IImageStore"),
        ("Rooms", "Images", "IImageStore"),
    ];

    public static bool IsOld(string area) => Old.Contains(area);

    public static IReadOnlyList<string> Violations(ArchUnitNET.Domain.Architecture architecture, string root)
    {
        var types = architecture.Types.ToList();
        var violations = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in types)
        {
            var from = Area(type, root);
            if (from is null || Old.Contains(from))
                continue;

            if (from != Shared && !Features.Contains(from))
            {
                violations.Add($"{type.FullName} is outside every feature folder of 2.2");
                continue;
            }

            foreach (var target in type.Dependencies.Select(d => d.Target))
            {
                var to = Area(target, root);
                if (to is null || to == from || to == Shared || Opened(types, root, from, to, target))
                    continue;

                violations.Add($"{type.FullName} ({from}) uses {target.FullName} ({to})");
            }
        }

        return [.. violations];
    }

    /// <summary>The first namespace segment below the root; null outside the root.</summary>
    public static string? Area(IType type, string root)
    {
        var name = type.Namespace?.FullName;
        return name is not null && name.StartsWith(root + ".", StringComparison.Ordinal)
            ? name[(root.Length + 1)..].Split('.')[0]
            : null;
    }

    private static bool Opened(List<IType> types, string root, string from, string to, IType target) => Doors
        .Where(door => door.From == from && door.To == to)
        .Any(door => types.Where(t => t.Name == door.Interface && Area(t, root) == to)
            .Any(i => i.FullName == target.FullName
                || i.Dependencies.Any(d => d.Target.FullName == target.FullName)));
}
