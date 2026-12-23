using System.Reflection;
using Avalonia;
using Avalonia.Platform;

namespace ArgoBooks.Mobile.Tests.Features.Contacts;

/// <summary>A do-nothing drawing platform, so view models that hand out the app's icon shapes can run without a real Avalonia app.</summary>
internal static class StubRenderPlatform
{
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly object Gate = new();

    private static bool _done;

    public static void Ensure()
    {
        lock (Gate)
        {
            if (_done)
                return;
            // Avalonia's reference assembly hides the locator's setters, which exist at run time.
            var locator = typeof(AvaloniaLocator).GetProperty("CurrentMutable", AnyStatic)!.GetValue(null)!;
            var existing = locator.GetType().GetMethod("GetService", [typeof(Type)])?.Invoke(locator, [typeof(IPlatformRenderInterface)]);
            if (existing is null)
            {
                var binding = locator.GetType().GetMethod("Bind")!.MakeGenericMethod(typeof(IPlatformRenderInterface)).Invoke(locator, null)!;
                binding.GetType().GetMethod("ToConstant")!.MakeGenericMethod(typeof(IPlatformRenderInterface))
                    .Invoke(binding, [Stub.For(typeof(IPlatformRenderInterface))]);
            }
            _done = true;
        }
    }

    /// <summary>Answers every call with nothing: another stub for an interface, the default for a value, and null otherwise.</summary>
    public class Stub : DispatchProxy
    {
        public static object For(Type interfaceType) => DispatchProxy.Create(interfaceType, typeof(Stub));

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var type = targetMethod?.ReturnType;
            if (type is null || type == typeof(void))
                return null;
            if (type.IsInterface)
                return For(type);
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }
}
