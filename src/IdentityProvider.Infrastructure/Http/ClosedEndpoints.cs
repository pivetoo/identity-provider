using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityProvider.Infrastructure.Http;

public static class ClosedEndpoints
{
    /// <summary>Answers 401 on every endpoint that is not explicitly public or protected by its own policy.</summary>
    public static IServiceCollection AddClosedEndpoints(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services.AddSingleton<IAuthorizationMiddlewareResultHandler, ResultHandler>();
    }

    /// <summary>The default handler needs an authentication scheme to refuse a request, and there is none yet.</summary>
    private sealed class ResultHandler : IAuthorizationMiddlewareResultHandler
    {
        public Task HandleAsync(
            RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
        {
            // Without an endpoint there is nothing to protect, and the answer is 404.
            if (result.Succeeded || context.GetEndpoint() is null)
            {
                return next(context);
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
    }
}
