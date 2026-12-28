using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProfileService.Infrastructure.MessageBus;
using Xunit;

namespace ProfileService.Tests.Unit;

public sealed class RabbitMQOptionsTests
{
    [Theory]
    [InlineData("Host", null)]
    [InlineData("Port", null)]
    [InlineData("Port", "0")]
    [InlineData("Port", "65536")]
    [InlineData("Username", null)]
    [InlineData("Password", null)]
    [InlineData("Password", "  ")]
    [InlineData("RegistrationQueue", null)]
    [InlineData("AdSummaryQueue", " ")]
    public void StartupRejectsInvalidBrokerSettings(string key, string? value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["RabbitMQ:Host"] = "rabbitmq",
            ["RabbitMQ:Port"] = "5672",
            ["RabbitMQ:Username"] = "test",
            ["RabbitMQ:Password"] = "test",
            ["RabbitMQ:RegistrationQueue"] = "registrations",
        };

        if (value is null)
            settings.Remove($"RabbitMQ:{key}");
        else
            settings[$"RabbitMQ:{key}"] = value;

        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection().AddMessageBus(config).BuildServiceProvider();
        var validator = provider.GetRequiredService<IStartupValidator>();

        var error = Assert.Throws<OptionsValidationException>(validator.Validate);
        Assert.Contains(key, error.Message);
    }
}
