using Business.Shared;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class BookingRulesTests
{
    [Theory]
    [InlineData("100", 1, "0", "100", "0", "100")]
    [InlineData("100", 3, "10", "300", "30", "330")]
    [InlineData("99.99", 3, "7.5", "299.97", "22.50", "322.47")]       // 22.4978 rounds up
    [InlineData("0.05", 1, "10", "0.05", "0.01", "0.06")]              // 0.005 rounds half away from zero
    [InlineData("80.10", 1, "12.5", "80.10", "10.01", "90.11")]        // 10.0125
    [InlineData("1", 0, "10", "0", "0", "0")]
    public void The_price_is_the_nights_times_the_rate_plus_rounded_tax(string rate, int nights, string taxPercent,
        string subtotal, string tax, string total)
    {
        var price = BookingRules.Price(D(rate), nights, D(taxPercent));

        Assert.Equal(D(subtotal), price.Subtotal);
        Assert.Equal(D(tax), price.Tax);
        Assert.Equal(D(total), price.Total);
        Assert.Equal(price.Subtotal + price.Tax, price.Total);
        Assert.Equal(nights, price.Nights);
        Assert.Equal(D(rate), price.NightlyRate);
        Assert.Equal(D(taxPercent), price.TaxPercent);
    }

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Negative_nights_are_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BookingRules.Price(10, -1, 0));

    [Theory]
    [InlineData("  Grand Hotel ", "GRAND HOTEL")]
    [InlineData("grand hotel", "GRAND HOTEL")]
    public void Names_are_compared_ignoring_case_and_outer_spaces(string name, string expected) =>
        Assert.Equal(expected, NameRules.Normalize(name));
}

public sealed class HotelClockTests
{
    [Fact]
    public void The_date_is_the_one_in_the_hotels_zone()
    {
        // 20:00 UTC on 15 June: already the 16th in Auckland, still the 15th in Pago Pago.
        var clock = new HotelClock(new ControlledTime(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero)));

        Assert.Equal(new DateOnly(2026, 6, 16), clock.Today("Pacific/Auckland"));
        Assert.Equal(new DateOnly(2026, 6, 15), clock.Today("Pacific/Pago_Pago"));
        Assert.Equal(new DateOnly(2026, 6, 15), clock.Today("Etc/UTC"));
    }

    [Fact]
    public void An_unknown_zone_counts_as_UTC_instead_of_failing()
    {
        var clock = new HotelClock(new ControlledTime(new DateTimeOffset(2026, 6, 15, 23, 0, 0, TimeSpan.Zero)));

        Assert.Equal(new DateOnly(2026, 6, 15), clock.Today("Nowhere/Land"));
    }

    [Fact]
    public void The_zone_list_has_IANA_ids_and_the_default_zone()
    {
        Assert.Contains(TimeZoneCatalog.All, z => z.Id == "Europe/London");
        Assert.Contains(TimeZoneCatalog.All, z => z.Id == "Etc/UTC");
        Assert.All(TimeZoneCatalog.All, z => Assert.True(z.Id == "UTC" || z.Id.Contains('/')));
        Assert.True(TimeZoneCatalog.IsKnown("Pacific/Auckland"));
        Assert.False(TimeZoneCatalog.IsKnown("Nowhere/Land"));
        Assert.False(TimeZoneCatalog.IsKnown(""));
        Assert.False(TimeZoneCatalog.IsKnown(null));
    }
}
