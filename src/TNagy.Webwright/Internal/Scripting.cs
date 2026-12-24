using System.Reflection;
using System.Text.Json;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright.Internal;

/// <summary>A script run in every new document, and the sessions it has been registered with.</summary>
internal sealed class InitScript(string source)
{
    private readonly HashSet<CdpSession> _sessions = new();

    public string Source { get; } = source;

    /// <summary>True the first time for a session, so that setup and a broadcast do not both register it.</summary>
    public bool Claim(CdpSession session)
    {
        lock (_sessions)
        {
            return _sessions.Add(session);
        }
    }
}

/// <summary>A .NET callback that pages call as a function of <c>window</c>.</summary>
internal sealed class Binding(string name, Delegate callback, bool hasSource)
{
    /// <summary>The one protocol binding that all exposed functions send their calls through.</summary>
    public const string Channel = "__webwright_binding";

    public string Name { get; } = name;

    public InitScript Script { get; } = new($$"""
(() => {
  const name = {{JsonSerializer.Serialize(name)}};
  if (!window.__webwright_calls) Object.defineProperty(window, '__webwright_calls', { value: { next: 0, pending: new Map() } });
  if (window[name] && window[name].__webwright) return;
  const calls = window.__webwright_calls;
  const call = (...args) => new Promise((resolve, reject) => {
    const id = ++calls.next;
    calls.pending.set(id, { resolve, reject });
    try {
      window.{{Channel}}(JSON.stringify({ name, id, args }));
    } catch (error) {
      calls.pending.delete(id);
      reject(error);
    }
  });
  Object.defineProperty(call, '__webwright', { value: true });
  window[name] = call;
})()
""");

    public async Task<object?> InvokeAsync(BindingSource source, JsonElement[] arguments)
    {
        var invoke = callback.GetType().GetMethod("Invoke")!;
        var parameters = invoke.GetParameters();
        var values = new object?[parameters.Length];
        var first = 0;
        if (hasSource)
        {
            values[0] = source;
            first = 1;
        }

        for (var i = first; i < parameters.Length; i++)
        {
            var type = parameters[i].ParameterType;
            values[i] = i - first < arguments.Length
                ? arguments[i - first].Deserialize(type, Internal.Script.ValueOptions)
                : type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        object? result;
        try
        {
            result = callback.DynamicInvoke(values);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
        {
            throw new WebwrightException(inner.Message, inner);
        }

        // ValueTask and ValueTask<T> are turned into tasks.
        var declared = invoke.ReturnType;
        if (declared == typeof(ValueTask))
        {
            result = ((ValueTask)result!).AsTask();
        }
        else if (declared.IsGenericType && declared.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            result = declared.GetMethod("AsTask")!.Invoke(result, null);
            declared = typeof(Task<>).MakeGenericType(declared.GetGenericArguments());
        }

        if (result is not Task task)
        {
            return result;
        }

        await task.ConfigureAwait(false);
        return declared.IsGenericType ? declared.GetProperty("Result")!.GetValue(task) : null;
    }
}
