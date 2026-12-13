namespace SenzeExtremeWeather;

internal static class WeatherSeason
{
    internal static bool IsWinter => (Comfort.Common.Singleton<EFT.GameWorld>.Instance?.SeasonsController
        ?? Seasons.Controller)?.Season == ESeason.Winter;

    internal static string PrecipitationName => IsWinter ? "snow" : "rain";
}
