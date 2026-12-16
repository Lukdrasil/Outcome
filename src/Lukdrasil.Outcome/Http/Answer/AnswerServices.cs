using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome;

// What answering an error takes from the application. These services are singletons, so they are resolved once for each error mapping,
// which belongs to one application.
internal sealed class AnswerServices(IServiceProvider services)
{
    // One per application, as each has its own factory.
    private static readonly ConditionalWeakTable<ILoggerFactory, ILogger> _loggers = [];

    /// <summary>Null without logging. The answer then asks for the factory itself, and fails as it would.</summary>
    public ILogger? Logger { get; } = services.GetService<ILoggerFactory>() is { } factory
        ? _loggers.GetValue(factory, static factory => factory.CreateLogger("Lukdrasil.Outcome"))
        : null;

    /// <summary>Null when ProblemHttpResult writes the problem.</summary>
    public ProblemWriter.Layout? Problems { get; } = ProblemWriter.LayoutOf(services);
}
