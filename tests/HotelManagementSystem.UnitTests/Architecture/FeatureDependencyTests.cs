using ArchUnitNET.Loader;
using Business.Shared;

namespace HotelManagementSystem.UnitTests.Architecture;

public sealed class FeatureDependencyTests
{
    private const string Sample = "HotelManagementSystem.UnitTests.Architecture.Sample";

    private static readonly ArchUnitNET.Domain.Architecture Business =
        new ArchLoader().LoadAssemblies(typeof(AppException).Assembly).Build();

    private static readonly ArchUnitNET.Domain.Architecture Tests =
        new ArchLoader().LoadAssemblies(typeof(FeatureDependencyTests).Assembly).Build();

    [Fact]
    public void Features_depend_only_as_the_architecture_allows() =>
        Assert.Empty(FeatureRules.Violations(Business, "Business"));

    /// <summary>Guards the test above against passing because nothing was read.</summary>
    [Fact]
    public void The_business_assembly_is_read_with_its_dependencies()
    {
        var accounts = Business.Types.Where(t => FeatureRules.Area(t, "Business") == "Accounts").ToList();

        Assert.Contains(accounts, t => t.Name == "AccountService");
        Assert.Contains(accounts.SelectMany(t => t.Dependencies), d => d.Target.FullName == "Business.Shared.Actor");
    }

    /// <summary>
    /// The sample types break the table from an async method body, a lambda and a type argument, and use each allowed
    /// door once.
    /// </summary>
    [Fact]
    public void A_broken_rule_is_found()
    {
        var found = FeatureRules.Violations(Tests, Sample)
            .Select(v => v.Replace(Sample + ".", "", StringComparison.Ordinal)).ToList();

        Assert.Contains(found, v => v.StartsWith("Accounts.InAsyncBody", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Reviews.InLambda", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Catalog.InTypeArgument", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Bookings.PastTheDoor", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Shared.FromShared", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.Contains("Allowed", StringComparison.Ordinal));
    }
}
