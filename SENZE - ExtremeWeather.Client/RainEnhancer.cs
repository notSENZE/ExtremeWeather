using EFT.Weather;
using RenderStackStructure.Core;
using RenderStackStructure.RainfallDropsStructure;
using UnityEngine;

namespace SenzeExtremeWeather;

internal sealed class RainEnhancer
{
    private RainfallDrops _rain;
    private RainfallDropsProfile _profile;
    private RainSplashController _splashes;
    private Vector2 _density;
    private float _alpha;
    private float _splashCount;
    private float _lastExtra = -1f;

    internal void Apply(IWeatherController weather, float stormStrength, float extraPercent, float maximumDensityMultiplier)
    {
        var rain = RenderStackInstance.GetFeature<IRainfallDrops>()?.TryCast<RainfallDrops>();
        var profile = rain?.Profile;
        if (profile == null)
        {
            Restore();
            return;
        }

        if (_profile == null || _profile.Pointer != profile.Pointer)
        {
            Restore();
            _rain = rain;
            _profile = profile;
            _density = profile.MinMaxDensity;
            _alpha = profile.DropsAlphaClose;
            _splashes = weather?.RainSplashController;
            _splashCount = _splashes != null ? _splashes._maxGeneratedParticlesInFrame : 0f;
        }

        var extra = Mathf.Clamp(extraPercent, 0f, 200f) / 100f * Mathf.Clamp01(stormStrength);
        if (Mathf.Approximately(extra, _lastExtra))
        {
            return;
        }
        var density = _density;
        density.y *= Mathf.Lerp(1f, Mathf.Clamp(maximumDensityMultiplier, 1f, 15f), Mathf.Clamp01(extra / 2f));
        _profile._minMaxDensity = density;
        _profile._dropsAlphaClose = _alpha * (1f + extra * 0.75f);
        if (_splashes != null)
        {
            _splashes._maxGeneratedParticlesInFrame = _splashCount * (1f + extra * 0.35f);
        }
        if (_rain._material != null)
        {
            _rain.ApplyCurrent();
        }
        _lastExtra = extra;
    }

    internal void Restore()
    {
        if (_profile != null)
        {
            _profile._minMaxDensity = _density;
            _profile._dropsAlphaClose = _alpha;
            if (_rain?._material != null)
            {
                _rain.ApplyCurrent();
            }
            if (_splashes != null)
            {
                _splashes._maxGeneratedParticlesInFrame = _splashCount;
            }
        }
        _rain = null;
        _profile = null;
        _splashes = null;
        _lastExtra = -1f;
    }
}
