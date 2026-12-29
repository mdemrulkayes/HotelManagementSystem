namespace Business.Shared.Emails;

/// <summary>A finished message: a one-line subject without control characters, plain text and simple HTML.</summary>
public sealed record EmailContent(string Subject, string Text, string Html);
