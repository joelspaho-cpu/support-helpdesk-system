using TicketSupportSystem.Services;

namespace TicketSupportSystem.Tests.Fakes;

public class FakeEmailService : IEmailService
{
    public List<(string To, string Subject, string Body)> Sent { get; } = new();

    public Task SendAsync(string to, string subject, string htmlBody)
    {
        lock (Sent) Sent.Add((to, subject, htmlBody)); // some tests send from several requests at once
        return Task.CompletedTask;
    }
}
