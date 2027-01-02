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
            if (result.Succeeded)
            {
                return next(context);
            }

            // Without an endpoint the answer is 404. Calling next would let a later middleware answer without protection.
            context.Response.StatusCode = context.GetEndpoint() is null
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
    }
}
