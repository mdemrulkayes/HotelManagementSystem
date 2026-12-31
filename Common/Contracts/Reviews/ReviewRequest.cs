namespace Common.Contracts.Reviews;

/// <summary>E15. 1 to 5 stars; 1 to 1000 characters of text. The room, the stay and the name come from the server.</summary>
public sealed record ReviewRequest(int Stars, string Text);
