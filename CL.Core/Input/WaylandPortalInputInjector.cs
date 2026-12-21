using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CL.Core.Services;
using Tmds.DBus.Protocol;

namespace CL.Core.Input;

public sealed class WaylandPortalInputInjector : IInputInjector, IDisposable
{
    private const string PortalBusName = "org.freedesktop.portal.Desktop";
    private const string PortalObjectPath = "/org/freedesktop/portal/desktop";
    private const string RemoteDesktopInterface = "org.freedesktop.portal.RemoteDesktop";
    private const string RequestInterface = "org.freedesktop.portal.Request";
    private const string SessionInterface = "org.freedesktop.portal.Session";

    private const int BtnLeft = 0x110;
    private const int BtnRight = 0x111;
    private const int BtnMiddle = 0x112;

    private readonly object _sync = new();
    private DBusConnection? _connection;
    private string? _sessionHandle;
    private int _warmUpStarted;
    private volatile bool _isAvailable;
    private volatile bool _initializationCompleted;
    private volatile bool _disposed;

    public string InjectorName => "WaylandPortal";
    public string? LastFailureReason { get; private set; }
    public bool IsInitializing => _warmUpStarted != 0 && !_isAvailable && !_initializationCompleted && !_disposed;
    public bool HasFailed => _initializationCompleted && !_isAvailable;
    public bool IsAvailable => _isAvailable && !_disposed && !string.IsNullOrEmpty(_sessionHandle);

    public void WarmUp()
    {
        if (_disposed || !OperatingSystem.IsLinux()) return;
        if (Interlocked.CompareExchange(ref _warmUpStarted, 1, 0) != 0) return;

        _ = Task.Run(InitializeSessionAsync);
    }

    public void KeyDown(VirtualKey key) => SendKeyDown(key);

    public void KeyUp(VirtualKey key) => SendKeyUp(key);

    public void MouseMoveRelative(int dx, int dy) => MoveMouseRelative(dx, dy);

    public void MouseDown(MouseButton button) => SendMouseButton(button, pressed: true);

    public void MouseUp(MouseButton button) => SendMouseButton(button, pressed: false);

    public void MouseWheel(int delta) => ScrollMouse(delta);

    public void SendKeyDown(VirtualKey key) => SendKey(key, state: 1);

    public void SendKeyUp(VirtualKey key) => SendKey(key, state: 0);

    public void MoveMouseRelative(int dx, int dy)
    {
        if (!IsAvailable || !LinuxInputHelpers.ShouldSendRelativeMouseMove(dx, dy)) return;
        var connection = _connection;
        var sessionHandle = _sessionHandle;
        if (connection == null || string.IsNullOrEmpty(sessionHandle)) return;

        try
        {
            var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: PortalBusName,
                path: PortalObjectPath,
                @interface: RemoteDesktopInterface,
                signature: "oa{sv}dd",
                member: "NotifyPointerMotion");
            writer.WriteObjectPath(sessionHandle);
            writer.WriteDictionary(new Dictionary<string, VariantValue>());
            writer.WriteDouble(dx);
            writer.WriteDouble(dy);
            var msg = writer.CreateMessage();
            _ = SendFireAndForgetAsync(connection, msg);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][WaylandPortal] NotifyPointerMotion failed: {ex.Message}");
        }
    }

    public void SendMouseButton(MouseButton button, bool pressed)
    {
        if (!IsAvailable) return;
        var connection = _connection;
        var sessionHandle = _sessionHandle;
        if (connection == null || string.IsNullOrEmpty(sessionHandle)) return;

        int code = button switch
        {
            MouseButton.Left => BtnLeft,
            MouseButton.Right => BtnRight,
            _ => BtnMiddle
        };

        try
        {
            var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: PortalBusName,
                path: PortalObjectPath,
                @interface: RemoteDesktopInterface,
                signature: "oa{sv}iu",
                member: "NotifyPointerButton");
            writer.WriteObjectPath(sessionHandle);
            writer.WriteDictionary(new Dictionary<string, VariantValue>());
            writer.WriteInt32(code);
            writer.WriteUInt32(pressed ? 1u : 0u);
            var msg = writer.CreateMessage();
            _ = SendFireAndForgetAsync(connection, msg);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][WaylandPortal] NotifyPointerButton failed: {ex.Message}");
        }
    }

    public void ScrollMouse(int delta)
    {
        if (!IsAvailable || delta == 0) return;
        var connection = _connection;
        var sessionHandle = _sessionHandle;
        if (connection == null || string.IsNullOrEmpty(sessionHandle)) return;

        int stepDirection = LinuxInputHelpers.NormalizePortalDiscreteWheelStep(delta);
        if (stepDirection == 0) return;

        int steps = Math.Abs(delta);
        for (int i = 0; i < steps; i++)
        {
            try
            {
                var writer = connection.GetMessageWriter();
                writer.WriteMethodCallHeader(
                    destination: PortalBusName,
                    path: PortalObjectPath,
                    @interface: RemoteDesktopInterface,
                    signature: "oa{sv}ui",
                    member: "NotifyPointerAxisDiscrete");
                writer.WriteObjectPath(sessionHandle);
                writer.WriteDictionary(new Dictionary<string, VariantValue>());
                writer.WriteUInt32(0u);
                writer.WriteInt32(stepDirection);
                var msg = writer.CreateMessage();
                _ = SendFireAndForgetAsync(connection, msg);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Gamepad][WaylandPortal] NotifyPointerAxisDiscrete failed: {ex.Message}");
                break;
            }
        }
    }

    private void SendKey(VirtualKey key, uint state)
    {
        if (!IsAvailable) return;
        var connection = _connection;
        var sessionHandle = _sessionHandle;
        if (connection == null || string.IsNullOrEmpty(sessionHandle)) return;

        int keycode = ToEvdevKeycode(key);
        if (keycode <= 0) return;

        try
        {
            var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: PortalBusName,
                path: PortalObjectPath,
                @interface: RemoteDesktopInterface,
                signature: "oa{sv}iu",
                member: "NotifyKeyboardKeycode");
            writer.WriteObjectPath(sessionHandle);
            writer.WriteDictionary(new Dictionary<string, VariantValue>());
            writer.WriteInt32(keycode);
            writer.WriteUInt32(state);
            var msg = writer.CreateMessage();
            _ = SendFireAndForgetAsync(connection, msg);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][WaylandPortal] NotifyKeyboardKeycode failed: {ex.Message}");
        }
    }

    private static async Task SendFireAndForgetAsync(DBusConnection connection, MessageBuffer message)
    {
        try
        {
            await connection.CallMethodAsync(message).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][WaylandPortal] D-Bus call failed: {ex.Message}");
        }
    }

    private async Task InitializeSessionAsync()
    {
        try
        {
            string? address = DBusAddress.Session;
            if (string.IsNullOrEmpty(address))
            {
                LastFailureReason = "D-Bus session address is unavailable";
                PreviewConsoleLogger.Warn($"[Gamepad][WaylandPortal] {LastFailureReason}");
                return;
            }

            var connection = new DBusConnection(address);
            await connection.ConnectAsync().ConfigureAwait(false);

            lock (_sync)
            {
                if (_disposed)
                {
                    connection.Dispose();
                    return;
                }
                _connection = connection;
            }

            string sessionToken = CreateToken("cl_session");
            var createOptions = new Dictionary<string, VariantValue>
            {
                ["session_handle_token"] = VariantValue.String(sessionToken)
            };

            var (createCode, createResults) = await CallPortalRequestAsync(
                connection,
                "CreateSession",
                "a{sv}",
                (ref MessageWriter writer, string handleToken) =>
                {
                    createOptions["handle_token"] = VariantValue.String(handleToken);
                    writer.WriteDictionary(createOptions);
                }).ConfigureAwait(false);

            if (createCode != 0 || !createResults.TryGetValue("session_handle", out var handleValue))
            {
                LastFailureReason = $"CreateSession failed with code {createCode}";
                PreviewConsoleLogger.Warn($"[Gamepad][WaylandPortal] {LastFailureReason}");
                return;
            }

            string sessionHandle = handleValue.GetString();
            if (string.IsNullOrEmpty(sessionHandle))
            {
                LastFailureReason = "CreateSession returned empty session_handle";
                PreviewConsoleLogger.Warn($"[Gamepad][WaylandPortal] {LastFailureReason}");
                return;
            }

            var selectOptions = new Dictionary<string, VariantValue>
            {
                ["types"] = VariantValue.UInt32(3u),
                ["persist_mode"] = VariantValue.UInt32(2u)
            };

            string? savedToken = SettingsManager.Default.RemoteDesktopRestoreToken;
            if (!string.IsNullOrWhiteSpace(savedToken))
            {
                selectOptions["restore_token"] = VariantValue.String(savedToken);
            }

            var (selectCode, _) = await CallPortalRequestAsync(
                connection,
                "SelectDevices",
                "oa{sv}",
                (ref MessageWriter writer, string handleToken) =>
                {
                    selectOptions["handle_token"] = VariantValue.String(handleToken);
                    writer.WriteObjectPath(sessionHandle);
                    writer.WriteDictionary(selectOptions);
                }).ConfigureAwait(false);

            if (selectCode != 0)
            {
                LastFailureReason = $"SelectDevices failed with code {selectCode}";
                PreviewConsoleLogger.Warn($"[Gamepad][WaylandPortal] {LastFailureReason}");
                return;
            }

            var startOptions = new Dictionary<string, VariantValue>();
            var (startCode, startResults) = await CallPortalRequestAsync(
                connection,
                "Start",
                "osa{sv}",
                (ref MessageWriter writer, string handleToken) =>
                {
                    startOptions["handle_token"] = VariantValue.String(handleToken);
                    writer.WriteObjectPath(sessionHandle);
                    writer.WriteString(string.Empty);
                    writer.WriteDictionary(startOptions);
                }).ConfigureAwait(false);

            if (startCode != 0)
            {
                LastFailureReason = $"Start failed or denied with code {startCode}";
                PreviewConsoleLogger.Warn($"[Gamepad][WaylandPortal] {LastFailureReason}");
                return;
            }

            if (startResults.TryGetValue("restore_token", out var restoreTokenValue))
            {
                string newToken = restoreTokenValue.GetString();
                if (!string.IsNullOrWhiteSpace(newToken) &&
                    !string.Equals(SettingsManager.Default.RemoteDesktopRestoreToken, newToken, StringComparison.Ordinal))
                {
                    SettingsManager.Default.RemoteDesktopRestoreToken = newToken;
                    SettingsManager.Save();
                }
            }

            LastFailureReason = null;
            _sessionHandle = sessionHandle;
            _isAvailable = true;
            PreviewConsoleLogger.Info("[Gamepad][WaylandPortal] RemoteDesktop session initialized");
        }
        catch (Exception ex)
        {
            LastFailureReason = ex.Message;
            PreviewConsoleLogger.Warn($"[Gamepad][WaylandPortal] Session initialization failed: {ex.Message}");
            _isAvailable = false;
        }
        finally
        {
            _initializationCompleted = true;
        }
    }

    private delegate void RequestPayloadWriter(ref MessageWriter writer, string handleToken);

    private static async Task<(uint ResponseCode, Dictionary<string, VariantValue> Results)> CallPortalRequestAsync(
        DBusConnection connection,
        string member,
        string signature,
        RequestPayloadWriter payloadWriter)
    {
        string handleToken = CreateToken("cl_req");
        string uniqueName = (connection.UniqueName ?? string.Empty).TrimStart(':').Replace('.', '_');
        string expectedPath = $"/org/freedesktop/portal/desktop/request/{uniqueName}/{handleToken}";

        var tcs = new TaskCompletionSource<(uint, Dictionary<string, VariantValue>)>(TaskCreationOptions.RunContinuationsAsynchronously);

        var rule = new MatchRule
        {
            Type = MessageType.Signal,
            Sender = PortalBusName,
            Path = expectedPath,
            Interface = RequestInterface,
            Member = "Response"
        };

        using var subscription = await connection.AddMatchAsync(
            rule,
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                uint code = reader.ReadUInt32();
                var results = reader.ReadDictionaryOfStringToVariantValue();
                return (code, results);
            },
            notification =>
            {
                if (notification.HasValue)
                {
                    tcs.TrySetResult(notification.Value);
                }
                else if (notification.IsCompletion)
                {
                    tcs.TrySetResult((2u, new Dictionary<string, VariantValue>()));
                }
            }).ConfigureAwait(false);

        var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: PortalBusName,
            path: PortalObjectPath,
            @interface: RemoteDesktopInterface,
            signature: signature,
            member: member);
        payloadWriter(ref writer, handleToken);
        var message = writer.CreateMessage();

        await connection.CallMethodAsync(message).ConfigureAwait(false);

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var registration = timeoutCts.Token.Register(() => tcs.TrySetResult((2u, new Dictionary<string, VariantValue>())));
        return await tcs.Task.ConfigureAwait(false);
    }

    private static string CreateToken(string prefix)
    {
        return $"{prefix}_{Guid.NewGuid():N}";
    }

    internal static int ToEvdevKeycode(VirtualKey key)
    {
        return key switch
        {
            VirtualKey.W => 17,
            VirtualKey.A => 30,
            VirtualKey.S => 31,
            VirtualKey.D => 32,
            VirtualKey.Space => 57,
            VirtualKey.LeftShift => 42,
            VirtualKey.E => 18,
            VirtualKey.Q => 16,
            VirtualKey.Escape => 1,
            VirtualKey.Tab => 15,
            VirtualKey.F5 => 63,
            VirtualKey.Up => 103,
            VirtualKey.Down => 108,
            VirtualKey.Left => 105,
            VirtualKey.Right => 106,
            _ => 0
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _isAvailable = false;

        DBusConnection? connection;
        string? sessionHandle;
        lock (_sync)
        {
            connection = _connection;
            sessionHandle = _sessionHandle;
            _connection = null;
            _sessionHandle = null;
        }

        if (connection != null)
        {
            if (!string.IsNullOrEmpty(sessionHandle))
            {
                try
                {
                    var writer = connection.GetMessageWriter();
                    writer.WriteMethodCallHeader(
                        destination: PortalBusName,
                        path: sessionHandle,
                        @interface: SessionInterface,
                        member: "Close");
                    var msg = writer.CreateMessage();
                    connection.CallMethodAsync(msg).GetAwaiter().GetResult();
                }
                catch { }
            }

            try { connection.Dispose(); } catch { }
        }
    }
}
