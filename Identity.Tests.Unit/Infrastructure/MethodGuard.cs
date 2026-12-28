namespace Identity.Tests.Unit.Infrastructure;

using System.Reflection;

internal static class MethodGuard
{
    internal static async Task<(Exception? Thrown, string? ExpectedParamName)> InvokeAsync(Type type, string methodName, object? target, object?[] arguments)
    {
        var method = type.GetMethod(methodName) ?? throw new InvalidOperationException($"{type.Name} has no public method named {methodName}.");
        var expectedParamName = method.GetParameters()[Array.IndexOf(arguments, null)].Name;
        try
        {
            if (method.Invoke(target, arguments) is Task running)
            {
                await running;
            }

            return (null, expectedParamName);
        }
        catch (TargetInvocationException exception)
        {
            return (exception.InnerException, expectedParamName);
        }
        catch (ArgumentNullException exception)
        {
            return (exception, expectedParamName);
        }
    }
}
