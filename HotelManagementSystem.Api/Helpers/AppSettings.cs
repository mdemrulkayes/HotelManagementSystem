namespace HotelManagementSystem.Api.Helpers
{
    public class AppSettings
    {
        public string SecretKey { get; set; } = "";
        public string ValidAudience { get; set; } = "";
        public string ValidIssuer { get; set; } = "";
    }
}
