namespace ProfileService.Web.Registrations;

public sealed class RegistrationOptions
{
    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 5672;

    public string Username { get; set; } = "guest";

    public string Password { get; set; } = "guest";

    public string RegistrationQueue { get; set; } = "profile-registrations";
}
