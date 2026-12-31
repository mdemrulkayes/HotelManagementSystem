namespace HotelManagementSystem.Components;

/// <summary>What a <c>Field</c> gives its control: splat <see cref="Attributes"/> onto the input.</summary>
public sealed record FieldContext(string Id, IReadOnlyDictionary<string, object> Attributes);
