namespace Common.Contracts.Rooms;

/// <summary>A stored room photo: the file name in the images folder and its absolute address.</summary>
public sealed record RoomImage(string FileName, string Url);
