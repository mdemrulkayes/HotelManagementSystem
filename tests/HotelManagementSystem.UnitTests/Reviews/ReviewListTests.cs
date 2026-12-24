using Bunit;
using Business.Reviews;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Reviews;
using HotelManagementSystem.UnitTests.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Reviews;

internal sealed class FakeReviewAdmin : FakeService, IReviewAdminService
{
    public List<ReviewRow> Rows { get; } = [];
    public List<string> Calls { get; } = [];
    public (int? HotelId, bool? Hidden, int Page)? LastQuery { get; private set; }
    public Exception? ChangeFailure { get; set; }
    public TaskCompletionSource? Gate { get; set; }

    public Task<PagedResult<ReviewRow>> ListAsync(Actor a, int? hotelId, bool? hidden, int page, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        LastQuery = (hotelId, hidden, page);
        var all = Rows.Where(r => hidden is null || r.IsHidden == hidden).ToList();
        return Task.FromResult(new PagedResult<ReviewRow>(all.Skip((page - 1) * 25).Take(25).ToList(), page, 25, all.Count));
    }

    public async Task SetHiddenAsync(Actor a, int id, bool hidden, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        Calls.Add($"{(hidden ? "hide" : "show")} {id}");
        if (Gate is not null) await Gate.Task;
        if (ChangeFailure is not null) throw ChangeFailure;
        var index = Rows.FindIndex(r => r.Id == id);
        if (index < 0) throw new AppException(ErrorCodes.NotFound, "Review not found.");
        Rows[index] = Rows[index] with { IsHidden = hidden };
    }

    public static ReviewRow Row(int id, string text = "Lovely", bool hidden = false, int stars = 4) => new(id,
        new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc), "Harbour", "Sea View", "Ann", stars, text, hidden);
}

/// <summary>A7: reviews (RV-03).</summary>
public sealed class ReviewListTests : AdminTestBase
{
    private readonly FakeReviewAdmin _reviews = new();

    public ReviewListTests() => Services.AddSingleton<IReviewAdminService>(_reviews);

    [Fact]
    public void Reviews_are_listed_with_date_room_guest_stars_text_state_and_an_action_naming_its_review()
    {
        _reviews.Rows.AddRange([FakeReviewAdmin.Row(1, "Lovely"), FakeReviewAdmin.Row(2, "Awful", hidden: true, stars: 1)]);

        var page = Render<ReviewList>();

        var rows = page.FindAll("tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("15 Jun 2026", rows[0].TextContent);
        Assert.Contains("Harbour, Sea View", rows[0].TextContent);
        Assert.Contains("Ann", rows[0].TextContent);
        Assert.Contains("4 of 5 stars", rows[0].TextContent);
        Assert.Contains("Visible", rows[0].TextContent);
        Assert.Contains("Hidden", rows[1].TextContent);
        Assert.Equal("Hide review by Ann of Sea View", rows[0].QuerySelector("button")!.TextContent.Trim());
        Assert.Equal("Restore review by Ann of Sea View", rows[1].QuerySelector("button")!.TextContent.Trim());
        Assert.Equal("2 reviews", page.Find(".result-count").TextContent);
        Assert.Equal("user-1", _reviews.LastActor!.UserId);
    }

    [Fact]
    public void Markup_in_a_review_is_shown_as_plain_text()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(1, "<script>alert(1)</script><b>bold</b> & more"));

        var page = Render<ReviewList>();

        Assert.Empty(page.FindAll("td script, td b"));
        Assert.Equal("<script>alert(1)</script><b>bold</b> & more", page.Find(".review-text").TextContent);
        Assert.Contains("&lt;script&gt;", page.Markup);
    }

    [Fact]
    public void Hiding_asks_the_service_says_what_it_means_and_the_row_becomes_hidden()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(7));
        var page = Render<ReviewList>();

        page.Find("tbody button").Click();

        Assert.Equal(["hide 7"], _reviews.Calls);
        Assert.Equal("Review hidden. It no longer counts in the rating.", page.Find(".banner-success").TextContent.Trim());
        Assert.Contains("Hidden", page.Find("tbody tr").TextContent);
        Assert.StartsWith("Restore", page.Find("tbody button").TextContent.Trim());
    }

    [Fact]
    public void Restoring_needs_no_dialog_and_counts_again()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(7, hidden: true));
        var page = Render<ReviewList>();

        page.Find("tbody button").Click();

        Assert.Equal(["show 7"], _reviews.Calls);
        Assert.Equal("Review restored. It counts in the rating again.", page.Find(".banner-success").TextContent.Trim());
        Assert.Empty(page.FindAll("dialog[open], [role=dialog]"));
    }

    [Fact]
    public void A_review_that_is_gone_shows_the_service_text_and_the_list_is_reloaded()
    {
        _reviews.Rows.AddRange([FakeReviewAdmin.Row(1), FakeReviewAdmin.Row(2)]);
        var page = Render<ReviewList>();
        _reviews.Rows.RemoveAt(0);

        page.FindAll("tbody button")[0].Click();

        Assert.Contains("Review not found.", page.Find(".banner-danger").TextContent);
        Assert.Single(page.FindAll("tbody tr"));
        Assert.Empty(page.FindAll(".banner-success"));
    }

    [Fact]
    public void An_unexpected_failure_shows_a_reference_and_no_exception_text()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(1));
        var page = Render<ReviewList>();
        _reviews.ChangeFailure = new InvalidOperationException("secret detail");

        page.Find("tbody button").Click();

        Assert.DoesNotContain("secret detail", page.Markup);
        Assert.Contains("Reference:", page.Find(".banner-danger").TextContent);
        Assert.Contains("Hide", page.Find("tbody button").TextContent);
    }

    [Fact]
    public void While_a_change_runs_the_buttons_are_off_so_a_repeat_press_does_nothing()
    {
        _reviews.Rows.AddRange([FakeReviewAdmin.Row(1), FakeReviewAdmin.Row(2)]);
        var page = Render<ReviewList>();
        _reviews.Gate = new TaskCompletionSource();

        page.FindAll("tbody button")[0].Click();
        Assert.All(page.FindAll("tbody button"), b => Assert.True(b.HasAttribute("disabled")));
        _reviews.Gate.SetResult();

        page.WaitForAssertion(() => Assert.Single(_reviews.Calls));
    }

    [Fact]
    public void The_hotel_and_show_filters_are_sent_and_the_count_is_announced()
    {
        _reviews.Rows.AddRange([FakeReviewAdmin.Row(1), FakeReviewAdmin.Row(2, hidden: true)]);
        var page = Render<ReviewList>();

        page.Find("#filter-hotel").Change("1");
        Assert.Equal(1, _reviews.LastQuery!.Value.HotelId);
        page.Find("#filter-show").Change("hidden");

        Assert.Equal((1, true, 1), _reviews.LastQuery.Value);
        Assert.Equal("1 review", page.Find(".result-count").TextContent);
        Assert.Equal(["All", "Harbour"], page.FindAll("#filter-hotel option").Select(o => o.TextContent));
    }

    [Fact]
    public void A_long_list_is_paged_by_25()
    {
        _reviews.Rows.AddRange(Enumerable.Range(1, 30).Select(i => FakeReviewAdmin.Row(i)));
        var page = Render<ReviewList>();
        Assert.Equal(25, page.FindAll("tbody tr").Count);

        page.FindAll(".pager button").Single(b => b.TextContent == "Next").Click();

        Assert.Equal(5, page.FindAll("tbody tr").Count);
        Assert.Equal(2, _reviews.LastQuery!.Value.Page);
    }

    [Fact]
    public void Without_reviews_the_page_says_so()
    {
        var page = Render<ReviewList>();

        Assert.Contains("No reviews yet.", page.Markup);
        Assert.Empty(page.FindAll("table"));
    }

    [Fact]
    public void A_filter_without_matches_offers_to_clear_it()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(1));
        var page = Render<ReviewList>();

        page.Find("#filter-show").Change("hidden");

        Assert.Contains("No reviews match these filters.", page.Markup);
        page.FindAll("button").Single(b => b.TextContent == "Clear filters").Click();
        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void A_load_failure_shows_a_message_with_a_reference_and_can_be_retried()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(1));
        _reviews.Failure = new InvalidOperationException("db down");

        var page = Render<ReviewList>();

        Assert.DoesNotContain("db down", page.Markup);
        Assert.Contains("Reference:", page.Find(".banner-danger").TextContent);
        _reviews.Failure = null;
        page.FindAll(".banner-danger button").Single(b => b.TextContent.Contains("Try again")).Click();
        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void While_loading_a_skeleton_shows()
    {
        var gate = new TaskCompletionSource<bool>();
        Services.AddSingleton<IReviewAdminService>(new SlowReviews(gate.Task));

        var page = Render<ReviewList>();

        Assert.Contains("Loading reviews", page.Find(".loading-state").TextContent);
        gate.SetResult(true);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".loading-state")));
    }

    [Fact]
    public void If_the_hotel_filter_cannot_load_the_list_still_works()
    {
        _reviews.Rows.Add(FakeReviewAdmin.Row(1));
        Hotels.Failure = new InvalidOperationException("down");

        var page = Render<ReviewList>();

        Assert.Contains("The hotel filter could not be loaded.", page.Find(".banner-warning").TextContent);
        Assert.Empty(page.FindAll("#filter-hotel"));
        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void A_developer_reads_nothing()
    {
        State.SignIn(FakeState.Principal(AppRoles.Developer));
        _reviews.Rows.Add(FakeReviewAdmin.Row(1));

        var page = Render<ReviewList>();

        Assert.Contains("You do not have access to this.", page.Markup);
        Assert.Empty(page.FindAll("tbody tr"));
    }

    private sealed class SlowReviews(Task gate) : IReviewAdminService
    {
        public async Task<PagedResult<ReviewRow>> ListAsync(Actor a, int? hotelId, bool? hidden, int page, CancellationToken ct)
        {
            await gate;
            return new PagedResult<ReviewRow>([], 1, 25, 0);
        }

        public Task SetHiddenAsync(Actor a, int id, bool hidden, CancellationToken ct) => Task.CompletedTask;
    }
}
