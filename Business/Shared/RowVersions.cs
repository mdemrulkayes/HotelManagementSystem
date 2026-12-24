using System;
using System.Linq;
using Common.Contracts.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Data.SqlClient;

namespace Business.Shared;

/// <summary>The row version as the page holds it, and database errors that mean a rule of the business.</summary>
public static class RowVersions
{
    /// <summary>The refusal for a stale version, for example <c>The room has changed since you opened it.</c></summary>
    public static AppException Changed(string what) => new(ErrorCodes.NotAllowed,
        $"The {what} has changed since you opened it. Reload it and try again.");

    public static string Encode(byte[] version) => Convert.ToBase64String(version);

    /// <summary>A missing or unreadable version is treated like a stale one: the caller must reload.</summary>
    public static byte[] Decode(string? version)
    {
        try
        {
            if (!string.IsNullOrEmpty(version))
                return Convert.FromBase64String(version);
        }
        catch (FormatException)
        {
        }

        throw Changed("record");
    }

    /// <summary>True when a save failed because of a unique index (a name taken by a parallel request).</summary>
    public static bool IsDuplicate(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>True when a delete failed because a row still refers to it.</summary>
    public static bool IsStillReferenced(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 547 };
}
