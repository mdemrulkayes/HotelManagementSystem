using System.Collections.Generic;

namespace Common.Contracts.Shared;

/// <summary>One page of a list. Pages start at 1; a page past the end has no items.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
