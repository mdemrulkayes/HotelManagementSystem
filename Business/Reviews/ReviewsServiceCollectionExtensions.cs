using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Reviews;

public static class ReviewsServiceCollectionExtensions
{
    /// <summary>The host also registers <c>TimeProvider</c> and the context factory.</summary>
    public static IServiceCollection AddReviews(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<ListRoomReviews>()
        .AddScoped<AddReview>()
        .AddScoped<IReviewAdminService, ReviewAdminService>();
}
