using Common.Contracts.Rooms;

namespace Business.Images;

/// <summary>Exactly one of the two is set.</summary>
public sealed record ImageUploadResult(RoomImage? Image, ImageError? Error);
