using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace SenzeExtremeWeather;

[BepInPlugin(WeatherRuntime.PluginGuid, WeatherRuntime.PluginName, WeatherRuntime.PluginVersion)]
[BepInDependency("com.sptushonka.core", ">=5.0.1 <5.1.0")]
[BepInDependency("com.senze.bodycam", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("com.harmonyzt.winteroutbreak", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("com.fums.seasonsrestored", BepInDependency.DependencyFlags.SoftDependency)]
[BepInIncompatibility("com.samswat.timeweatherchanger")]
[BepInIncompatibility("com.killdg.returnofthunderstorms")]
[BepInProcess("EscapeFromTarkov.exe")]
public sealed class Plugin : BasePlugin
{
    public override void Load()
    {
        AddComponent<WeatherRuntime>().Initialize(Config, Log);
    }
}
