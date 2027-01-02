using IdentityProvider.Infrastructure;
using IdentityProvider.Infrastructure.Keys;
using IdentityProvider.Infrastructure.Mail;
using IdentityProvider.Worker.Emails;

namespace IdentityProvider.Worker;

public static class WorkerSetup
{
    /// <summary>Everything that runs in the background. Stops the startup if a setting is missing or wrong.</summary>
    public static IServiceCollection AddWorker(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddInfrastructure(configuration);
        services.AddSigningKeyProtector(configuration, environment);
        services.AddSingleton(MailSettings.FromConfiguration(configuration));
        services.AddSingleton<MailSender>();

        // Also registered as themselves, so that the tests can run them step by step.
        services.AddSingleton<EmailDispatcher>();
        services.AddHostedService(provider => provider.GetRequiredService<EmailDispatcher>());
        services.AddSingleton<EmailCleanup>();
        services.AddHostedService(provider => provider.GetRequiredService<EmailCleanup>());

        return services;
    }
}
