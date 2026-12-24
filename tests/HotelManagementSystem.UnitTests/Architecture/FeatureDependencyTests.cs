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

    [Fact]
    public void Only_the_room_lock_begins_a_transaction() =>
        Assert.Empty(TransactionRules.Violations(Business, "Business"));

    /// <summary>The business assembly really contains the lock and it really begins one, so the test above is not empty.</summary>
    [Fact]
    public void The_room_lock_is_read_and_does_begin_a_transaction()
    {
        var calls = Business.Types.Where(t => t.FullName.StartsWith("Business.Shared.RoomLock", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies).OfType<ArchUnitNET.Domain.Dependencies.MethodCallDependency>()
            .Select(d => d.TargetMember.Name);

        Assert.Contains(calls, name => name.StartsWith("BeginTransaction", StringComparison.Ordinal));
    }

    [Fact]
    public void A_transaction_begun_elsewhere_is_found_in_a_method_body_and_a_lambda_but_not_in_the_lock()
    {
        var found = TransactionRules.Violations(Tests, Sample)
            .Select(v => v.Replace(Sample + ".", "", StringComparison.Ordinal)).ToList();

        Assert.Contains(found, v => v.StartsWith("Rooms.BeginsInAsyncBody", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Rooms.BeginsInLambda", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.Contains("SavesWithoutTransaction", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.StartsWith("Shared.RoomLock", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_booking_rules_set_a_bookings_state() =>
        Assert.Empty(BookingStateRules.Violations(Business, "Business"));

    /// <summary>The rules class really sets the state, so the test above is not empty.</summary>
    [Fact]
    public void The_booking_rules_are_read_and_do_set_the_state()
    {
        var calls = Business.Types.Where(t => t.FullName.StartsWith("Business.Shared.BookingRules", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies).OfType<ArchUnitNET.Domain.Dependencies.MethodCallDependency>()
            .Select(d => d.TargetMember.Name.Split('(')[0]).ToList();

        Assert.Contains("set_Status", calls);
        Assert.Contains("set_RefundState", calls);
    }

    [Fact]
    public void State_set_elsewhere_is_found_in_a_method_body_and_a_lambda_but_not_in_the_rules_or_in_reads()
    {
        var found = BookingStateRules.Violations(Tests, Sample)
            .Select(v => v.Replace(Sample + ".", "", StringComparison.Ordinal)).ToList();

        Assert.Contains(found, v => v.StartsWith("Bookings.SetsStatus", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Bookings.SetsRefundInLambda", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Bookings.CreatesBooking", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Bookings.WritesHistory", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.StartsWith("Bookings.OnlyReads", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.StartsWith("Shared.BookingRules", StringComparison.Ordinal));
    }

    /// <summary>The gateway's result types, and the enums inside them, are reachable through the one door; nothing else of Payments is.</summary>
    [Fact]
    public void Bookings_reaches_the_gateway_and_its_result_types_only()
    {
        var types = Business.Types.Where(t => FeatureRules.Area(t, "Business") == "Payments").Select(t => t.Name).ToList();

        Assert.Contains("IPaymentGateway", types);
        Assert.Contains("SessionCreation", types);
        Assert.Contains("SessionCreationKind", types);
    }
}
