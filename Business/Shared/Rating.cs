using System;

namespace Business.Shared;

/// <summary>The rating of a room: the average of its visible reviews with one decimal, null without reviews (5.3).</summary>
public static class Rating
{
    public static decimal? Average(int count, long starSum) =>
        count <= 0 ? null : Math.Round((decimal)starSum / count, 1, MidpointRounding.AwayFromZero);
}
