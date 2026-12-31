using System;

namespace Business.Reviews;

public sealed record ReviewRow(int Id, DateTime Date, string HotelName, string RoomName, string FirstName, int Stars,
    string Text, bool IsHidden);
