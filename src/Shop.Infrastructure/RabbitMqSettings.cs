using Microsoft.Extensions.Configuration;

namespace Shop.Infrastructure;

public sealed class RabbitMqSettings
{
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
    public string AmqpNodes { get; set; } = "localhost:5672";
    public string StreamNodes { get; set; } = "localhost:5552";

    public static RabbitMqSettings From(IConfiguration configuration) =>
        configuration.GetSection("RabbitMq").Get<RabbitMqSettings>() ?? new RabbitMqSettings();

    public static IReadOnlyList<(string Host, int Port)> ParseNodes(string nodes) =>
        nodes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
             .Select(n => n.Split(':'))
             .Select(p => (p[0], int.Parse(p[1])))
             .ToList();
}
