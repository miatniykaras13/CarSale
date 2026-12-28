using AdService.Infrastructure.MessageBus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AdService.Tests.Unit;

public sealed class RabbitMQOptionsTests
{
    [Theory]
    [InlineData("Host", null)]
    [InlineData("Username", null)]
    [InlineData("Password", null)]
    [InlineData("Password", "  ")]
    [InlineData("AdSummaryQueue", " ")]
    public void StartupRejectsInvalidBrokerSettings(string key, string? value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["RabbitMQ:Host"] = "rabbitmq",
            ["RabbitMQ:Username"] = "test",
            ["RabbitMQ:Password"] = "test-password",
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
        Assert.DoesNotContain("test-password", error.Message);
    }
}