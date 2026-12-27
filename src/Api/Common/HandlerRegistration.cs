namespace VideoProcessor.Api.Common;

public static class HandlerRegistration
{
    /// <summary>
    /// Registers every slice's handler: each class in the Api assembly whose name ends in "Handler", under Features.
    /// A new slice then needs only its endpoint mapped in Program.cs.
    /// </summary>
    public static IServiceCollection AddFeatureHandlers(this IServiceCollection services)
    {
        var handlers = typeof(Program).Assembly.GetTypes().Where(type =>
            type is { IsClass: true, IsAbstract: false, IsNested: false }
            && type.Name.EndsWith("Handler", StringComparison.Ordinal)
            && type.Namespace?.StartsWith("VideoProcessor.Api.Features.", StringComparison.Ordinal) == true);

        foreach (var handler in handlers)
        {
            services.AddScoped(handler);
        }

        return services;
    }
}
