using JmcModLib.Config.UI;
using MegaCrit.Sts2.Core.Platform.Steam;
using Steamworks;

namespace JmcModLib.Input;

/// <summary>
/// Steam Input Digital Action 后端，用于轮询 JML 生成的逻辑动作并分发到热键系统。
/// </summary>
internal sealed class SteamInputBackend : IJmcInputBackend
{
    private const int MaxControllers = 16;
    private const int HandleRetryIntervalMs = 1000;

    private readonly Dictionary<string, InputDigitalActionHandle_t> actionHandles = new(StringComparer.Ordinal);
    private readonly HashSet<string> pressedActions = new(StringComparer.Ordinal);
    private int registryVersion;
    private int cachedRegistryVersion = -1;
    private int manifestRevision;
    private long nextHandleRetryAt;
    private bool unavailableLogged;
    private bool waitingControllerLogged;

    /// <inheritdoc />
    public string Name => "SteamInput";

    /// <inheritdoc />
    public void Initialize()
    {
        JmcInputActionRegistry.ActionsChanged += OnActionsChanged;
    }

    /// <inheritdoc />
    public void Process()
    {
        if (!JmcSteamInputManifestInstaller.IsManifestInstalled || !SteamInitializer.Initialized)
        {
            ReleaseAll();
            return;
        }

        int activeRevision = SteamInputManifestSubmissions.Revision;
        if (manifestRevision != activeRevision)
        {
            // 新清单可能为原有动作分配不同句柄。
            actionHandles.Clear();
            cachedRegistryVersion = -1;
            manifestRevision = activeRevision;
        }

        int currentVersion = Volatile.Read(ref registryVersion);
        IReadOnlyList<JmcInputActionDescriptor> actions = JmcInputActionRegistry.GetActions();
        if (actions.Count == 0)
        {
            ReleaseAll();
            return;
        }

        try
        {
            if (!TryGetController(out InputHandle_t controllerHandle))
            {
                ReleaseAll();
                LogWaitingControllerOnce();
                return;
            }

            waitingControllerLogged = false;
            EnsureActionHandles(actions, currentVersion);
            foreach (JmcInputActionDescriptor action in actions)
            {
                if (!actionHandles.TryGetValue(action.ActionId, out InputDigitalActionHandle_t actionHandle)
                    || actionHandle.Equals(default))
                {
                    continue;
                }

                InputDigitalActionData_t data = SteamInput.GetDigitalActionData(controllerHandle, actionHandle);
                bool pressed = data.bState == 1;
                bool wasPressed = pressedActions.Contains(action.ActionId);
                if (pressed == wasPressed)
                {
                    continue;
                }

                if (pressed)
                {
                    _ = pressedActions.Add(action.ActionId);
                    ModLogger.Info($"JML Steam Input 动作触发：{action.ActionId}", action.Assembly);
                }
                else
                {
                    _ = pressedActions.Remove(action.ActionId);
                }

                _ = JmcHotkeyManager.HandleInputAction(action.ActionId, pressed, null);
            }
        }
        catch (InvalidOperationException ex)
        {
            ReleaseAll();
            LogUnavailableOnce($"Steam Input 暂不可用，JML 热键已回退到 Godot 输入事件：{ex.Message}");
        }
        catch (Exception ex)
        {
            ReleaseAll();
            ModLogger.Error("轮询 JML Steam Input 动作失败。", ex);
        }
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        JmcInputActionRegistry.ActionsChanged -= OnActionsChanged;
        actionHandles.Clear();
        pressedActions.Clear();
        cachedRegistryVersion = -1;
        waitingControllerLogged = false;
        unavailableLogged = false;
    }

    private void EnsureActionHandles(IReadOnlyList<JmcInputActionDescriptor> actions, int currentVersion)
    {
        bool registryChanged = currentVersion != cachedRegistryVersion;
        long now = Environment.TickCount64;
        if (!registryChanged && now < nextHandleRetryAt)
        {
            return;
        }

        if (registryChanged && actionHandles.Count > 0)
        {
            var activeIds = actions.Select(static action => action.ActionId).ToHashSet(StringComparer.Ordinal);
            foreach (string id in actionHandles.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            {
                actionHandles.Remove(id);
                pressedActions.Remove(id);
            }
        }

        int newHandleCount = 0;
        int missingCount = 0;
        foreach (JmcInputActionDescriptor action in actions)
        {
            bool triedBefore = actionHandles.TryGetValue(action.ActionId, out InputDigitalActionHandle_t handle);
            if (handle != default)
            {
                continue;
            }

            string? error = null;
            try
            {
                handle = SteamInput.GetDigitalActionHandle(action.ActionId);
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
            }

            actionHandles[action.ActionId] = handle;
            if (handle != default)
            {
                newHandleCount++;
                continue;
            }

            missingCount++;
            if (!triedBefore)
            {
                ModLogger.Warn($"Steam Input 动作句柄尚未就绪，将稍后重试：{action.ActionId}。{error}", action.Assembly);
            }
        }

        if (newHandleCount > 0)
        {
            ModLogger.Info($"JML Steam Input 动作句柄已就绪 {actions.Count - missingCount}/{actions.Count}。");
        }
        // Steam 可在后续帧完成布局加载，届时只补取尚未就绪的句柄。
        nextHandleRetryAt = missingCount > 0 ? now + HandleRetryIntervalMs : long.MaxValue;
        cachedRegistryVersion = currentVersion;
    }

    private static bool TryGetController(out InputHandle_t controllerHandle)
    {
        InputHandle_t[] controllers = new InputHandle_t[MaxControllers];
        int count = SteamInput.GetConnectedControllers(controllers);
        if (count <= 0)
        {
            controllerHandle = default;
            return false;
        }

        controllerHandle = controllers[0];
        return true;
    }

    private void ReleaseAll()
    {
        foreach (string actionId in pressedActions.ToArray())
        {
            _ = JmcHotkeyManager.HandleInputAction(actionId, pressed: false, null);
        }

        pressedActions.Clear();
    }

    private void OnActionsChanged()
    {
        Interlocked.Increment(ref registryVersion);
    }

    private void LogUnavailableOnce(string message)
    {
        if (unavailableLogged)
        {
            return;
        }

        unavailableLogged = true;
        ModLogger.Warn(message);
    }

    private void LogWaitingControllerOnce()
    {
        if (waitingControllerLogged)
        {
            return;
        }

        waitingControllerLogged = true;
        ModLogger.Info("JML Steam Input 后端正在等待 Steam 控制器句柄。");
    }
}
