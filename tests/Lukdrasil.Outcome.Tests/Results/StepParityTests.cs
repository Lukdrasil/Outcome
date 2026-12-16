using System.Reflection;

namespace Lukdrasil.Outcome.Tests;

// A step added to one form of result must be added to the others, or listed here as an exception.
public class StepParityTests
{
    private static readonly string[] _notSteps = ["Equals", "GetHashCode", "ToString", "TryGetValue", "IsFailure"];

    [Fact]
    public void Every_step_exists_on_every_form()
    {
        HashSet<string> withValue = Steps(typeof(Result<>).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        HashSet<string> withoutValue = Steps(typeof(Result).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        HashSet<string> taskWithValue = Steps(Extensions(p => p.IsGenericType && p.GetGenericTypeDefinition() == typeof(Task<>) &&
            p.GenericTypeArguments[0].IsGenericType && p.GenericTypeArguments[0].GetGenericTypeDefinition() == typeof(Result<>)));
        HashSet<string> taskWithoutValue = Steps(Extensions(p => p == typeof(Task<Result>)));

        Assert.Empty(withValue.Except(withoutValue).Except(["WithoutValue"]));
        Assert.Empty(withoutValue.Except(withValue));
        Assert.Empty(withValue.Select(OnTask).Except(taskWithValue));
        Assert.Empty(withoutValue.Select(OnTask).Except(taskWithoutValue));
    }

    // An asynchronous action given to an Action would run as async void: nobody awaits it, and its exception ends the process.
    [Fact]
    public void Every_tap_takes_an_asynchronous_action_where_it_can_await_it()
    {
        MethodInfo[] all =
        [
            .. typeof(Result).GetMethods(), .. typeof(Result<>).GetMethods(), .. typeof(ResultTaskExtensions).GetMethods(),
        ];
        foreach (IGrouping<(Type?, string), MethodInfo> taps in all.Where(m => m.Name is "TapAsync" or "TapErrorAsync")
            .GroupBy(m => (m.IsStatic ? m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() : m.DeclaringType, m.Name)))
        {
            Assert.Contains(taps, m => m.GetParameters()[^1].ParameterType.GetMethod("Invoke")!.ReturnType == typeof(Task));
        }

        foreach (MethodInfo tap in all.Where(m => m.Name is "Tap" or "TapError" && Returns(m, typeof(Task))))
        {
            Assert.True(tap.GetCustomAttribute<ObsoleteAttribute>()?.IsError, $"{tap} must not compile.");
        }

        static bool Returns(MethodInfo m, Type type) => m.GetParameters()[^1].ParameterType.GetMethod("Invoke")!.ReturnType == type;
    }

    private static MethodInfo[] Extensions(Func<Type, bool> on) =>
        [.. typeof(ResultTaskExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.GetParameters() is [{ } first, ..] && on(first.ParameterType))];

    private static HashSet<string> Steps(IEnumerable<MethodInfo> methods) =>
        [.. methods.Where(m => !m.IsSpecialName && !_notSteps.Contains(m.Name)).Select(m => m.Name)];

    private static string OnTask(string step) => step is "Select" or "SelectMany" || step.EndsWith("Async", StringComparison.Ordinal) ? step : step + "Async";
}
