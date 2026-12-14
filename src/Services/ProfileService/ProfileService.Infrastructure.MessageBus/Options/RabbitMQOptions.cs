using System.ComponentModel.DataAnnotations;

namespace ProfileService.Infrastructure.MessageBus.Options;

public sealed class RabbitMQOptions
{
    [Required]
    public required string Host { get; init; }

    [Range(1, 65535)]
    public required int Port { get; init; }

    [Required]
    public required string Username { get; init; }

    [Required]
    public required string Password { get; init; }

    [Required]
    public required string RegistrationQueue { get; init; }
}
