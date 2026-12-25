namespace TNagy.Webwright;

/// <summary>Gets the class behind an interface. The library drives the browser through its own classes, so it cannot use
/// another implementation of an interface, such as a test fake.</summary>
internal static class Concrete
{
    public static T Of<T>(object value, string parameterName) where T : class
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        return value as T ?? throw new ArgumentException(
            $"A {typeof(T).Name} of this library is needed, not {value.GetType().Name}.", parameterName);
    }
}
