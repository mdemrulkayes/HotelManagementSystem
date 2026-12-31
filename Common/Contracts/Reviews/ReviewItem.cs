using System;

namespace Common.Contracts.Reviews;

/// <summary>A review as the public sees it: first name only. <see cref="Text"/> is plain text; encode it on output.</summary>
public sealed record ReviewItem(int Id, string FirstName, int Stars, string Text, DateTime Date);
