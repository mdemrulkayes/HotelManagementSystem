namespace Common.Contracts.Catalog;

/// <summary>An id and a name: a room type, an amenity or a hotel in a list.</summary>
public sealed record LookupItem(int Id, string Name);
