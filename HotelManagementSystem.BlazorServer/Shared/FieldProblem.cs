namespace HotelManagementSystem.BlazorServer.Shared;

/// <summary>One message of a form, and the id of the control it is about.</summary>
public sealed record FieldProblem(string FieldId, string Message);
