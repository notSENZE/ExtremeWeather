using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace SenzeExtremeWeather;

internal sealed class BotHearingSensorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotHearingSensor), "OnSoundPlayedInner");

    [PatchPrefix]
    private static void Prefix(IPlayer __0, ref float __2, AISoundType __3)
    {
        if (WeatherRuntime.TryGetBotHearingModifier(__0, __3, out var modifier))
        {
            __2 *= modifier;
        }
    }
}
