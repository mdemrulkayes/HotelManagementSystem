namespace Business.Catalog;

/// <summary><see cref="RoomCount"/> counts every room that has it, deleted ones too, because they also stop its deletion.</summary>
public sealed record CatalogRow(int Id, string Name, int RoomCount);
