using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;

namespace JmcModLib.Input;

/// <summary>
/// 所有本地和工坊 MOD 加载完成后，将已注册的手柄动作一次性交给 Steam。
/// </summary>
[HarmonyPatch(typeof(OneTimeInitialization), nameof(OneTimeInitialization.ExecuteEssential))]
internal static class SteamInputPatches
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        JmcSteamInputManifestInstaller.InstallRegisteredActions();
    }
}
