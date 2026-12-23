namespace HotelManagementSystem.BlazorWasm.Models.ViewModels;

/// <summary>The stay the guest chose, kept in local storage between pages.</summary>
public class HomeModelVm
{
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public double TotalDay { get; set; }

    public int Nights => Math.Max(0, (EndDate.Date - StartDate.Date).Days);

    public static HomeModelVm Tonight(TimeProvider clock)
    {
        var today = clock.GetLocalNow().Date;
        return new HomeModelVm { StartDate = today, EndDate = today.AddDays(1), TotalDay = 1 };
    }
}
