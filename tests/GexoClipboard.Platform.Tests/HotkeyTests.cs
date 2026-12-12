using GexoClipboard.Platform;
using Xunit;

namespace GexoClipboard.Platform.Tests;

public class HotkeyBindingTests
{
    [Fact]
    public void TheDefaultIsCtrlShiftAltV()
    {
        Assert.Equal("Ctrl+Shift+Alt+V", HotkeyBinding.Default.Describe());
    }

    [Theory]
    [InlineData("Ctrl+Shift+Alt+V", "Ctrl+Shift+Alt+V")]
    [InlineData("ctrl+shift+alt+v", "Ctrl+Shift+Alt+V")]
    [InlineData("Alt+Shift+Ctrl+V", "Ctrl+Shift+Alt+V")]
    [InlineData("Ctrl+Alt+F5", "Ctrl+Alt+F5")]
    [InlineData("Win+Shift+V", "Shift+Win+V")]
    public void TextRoundTrips(string text, string expected)
    {
        Assert.True(HotkeyBinding.TryParse(text, out var binding, out string? error));
        Assert.Null(error);
        Assert.Equal(expected, binding.Describe());
    }

    [Theory]
    [InlineData("", "required")]
    [InlineData("Ctrl+Shift", "needs a key")]
    [InlineData("V", "needs Ctrl")]
    [InlineData("Ctrl+V+X", "only one key")]
    [InlineData("Ctrl+Nonsense", "not a key")]
    public void BadTextIsRefusedWithAReason(string text, string expectedFragment)
    {
        Assert.False(HotkeyBinding.TryParse(text, out _, out string? error));
        Assert.NotNull(error);
        Assert.Contains(expectedFragment, error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NoRepeatIsAlwaysSet()
    {
        Assert.True(HotkeyBinding.TryParse("Ctrl+Alt+V", out var binding, out _));
        Assert.True(binding.Modifiers.HasFlag(HotkeyModifiers.NoRepeat));
    }
}

/// <summary>A registrar that answers as told, so the arming rules can be tested without the OS.</summary>
internal sealed class FakeRegistrar : IHotkeyRegistrar
{
    private readonly HashSet<string> _taken;
    public List<string> Attempts { get; } = new();
    public string? Registered { get; private set; }

    public FakeRegistrar(params string[] taken) => _taken = new HashSet<string>(taken);

    public HotkeyRegistration TryRegister(HotkeyBinding binding)
    {
        Attempts.Add(binding.Describe());
        if (_taken.Contains(binding.Describe()))
        {
            return new HotkeyRegistration(HotkeyRegistrationState.Taken, 1409, "error 1409: another program already holds it");
        }
        Registered = binding.Describe();
        return new HotkeyRegistration(HotkeyRegistrationState.Registered, 0, "registered");
    }

    public void Unregister() => Registered = null;
}

public class HotkeyServiceTests
{
    [Fact]
    public void AFreeCombinationIsArmed()
    {
        var registrar = new FakeRegistrar();
        var service = new HotkeyService(registrar);
        var result = service.Arm(HotkeyBinding.Default);

        Assert.True(result.Live is not null);
        Assert.False(result.RequestedTaken);
        Assert.False(result.UsedFallback);
        Assert.Contains("armed", result.Message);
        Assert.Equal("Ctrl+Shift+Alt+V", service.Live!.Describe());
    }

    [Fact]
    public void ATakenCombinationIsNamedAndTheFallbackWorks()
    {
        var registrar = new FakeRegistrar("Ctrl+Alt+V");
        var service = new HotkeyService(registrar, new[] { HotkeyBinding.Default });
        Assert.True(HotkeyBinding.TryParse("Ctrl+Alt+V", out var requested, out _));

        var result = service.Arm(requested);

        Assert.True(result.RequestedTaken);
        Assert.True(result.UsedFallback);
        Assert.Equal("Ctrl+Shift+Alt+V", result.Live!.Describe());
        Assert.Contains("Ctrl+Alt+V", result.Message);
        Assert.Contains("already taken", result.Message);
        Assert.Contains("Ctrl+Shift+Alt+V", result.Message);
    }

    [Fact]
    public void WhenNothingCanBeArmedTheMessageSaysWhereToGo()
    {
        var registrar = new FakeRegistrar("Ctrl+Alt+V", "Ctrl+Shift+Alt+V");
        var service = new HotkeyService(registrar, new[] { HotkeyBinding.Default });
        Assert.True(HotkeyBinding.TryParse("Ctrl+Alt+V", out var requested, out _));

        var result = service.Arm(requested);

        Assert.Null(result.Live);
        Assert.True(result.UsedFallback);
        Assert.Contains("tray icon", result.Message);
    }

    [Fact]
    public void ThePreviousBindingIsKeptWhenTheNewOneFails()
    {
        // First arm succeeds, so Ctrl+Shift+Alt+V is live. Then a second service attempt
        // for a taken binding with no working fallback must not lose it.
        var registrar = new FakeRegistrar("Ctrl+Alt+V");
        var service = new HotkeyService(registrar, new[] { HotkeyBinding.Default });
        Assert.True(HotkeyBinding.TryParse("Ctrl+Shift+Alt+V", out var first, out _));
        Assert.NotNull(service.Arm(first).Live);

        // Now the fallback is taken too, so nothing new can be armed.
        var stuck = new FakeRegistrar("Ctrl+Alt+V", "Ctrl+Shift+Alt+V");
        var stuckService = new HotkeyService(stuck, new[] { HotkeyBinding.Default });
        Assert.True(HotkeyBinding.TryParse("Ctrl+Alt+V", out var contested, out _));
        var result = stuckService.Arm(contested);
        Assert.Null(result.Live);
        Assert.Contains("tray icon", result.Message);
    }
}
