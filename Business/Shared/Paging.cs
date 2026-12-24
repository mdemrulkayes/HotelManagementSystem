using System;

namespace Business.Shared;

/// <summary>Rows to skip for a page. A page far past the end stays past the end instead of overflowing.</summary>
public static class Paging
{
    public static int Skip(int page, int pageSize) => (int)Math.Min((page - 1L) * pageSize, int.MaxValue);
}
