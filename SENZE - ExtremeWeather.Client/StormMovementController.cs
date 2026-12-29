using Comfort.Common;
using EFT;
using UnityEngine;

namespace SenzeExtremeWeather;

internal sealed class StormMovementController
{
    private Player _localPlayer;
    private float _nextUpdateTime;
    private float _speedMultiplier = 1f;
    private bool _stormActive;
    private bool _localPlayerOutside;

    internal void Update(float stormStrength, int maximumResistancePercent)
    {
        if (Time.unscaledTime < _nextUpdateTime)
        {
            return;
        }
        _nextUpdateTime = Time.unscaledTime + 0.25f;
        _localPlayer = Singleton<GameWorld>.Instance?.MainPlayer;
        _localPlayerOutside = _localPlayer != null && WeatherPrecipitation.IsCameraOutside;
        var active = _localPlayer != null && stormStrength > 0.001f && maximumResistancePercent > 0;
        var resistance = Mathf.Clamp(maximumResistancePercent / 100f, 0f, 0.5f);
        _speedMultiplier = active ? Mathf.Lerp(1f, 1f - resistance, Mathf.Clamp01(stormStrength)) : 1f;
        _stormActive = active;
    }

    internal bool TryGetSpeedMultiplier(Player player, MovementContext movementContext, out float multiplier)
    {
        multiplier = _speedMultiplier;
        if (!_stormActive || player == null || multiplier >= 0.999f || player.MovementContext?.Pointer != movementContext.Pointer)
        {
            return false;
        }
        if (player.Pointer == _localPlayer?.Pointer)
        {
            return _localPlayerOutside;
        }
        return player.IsAI && player.AIData != null && player.AIData.EnvironmentId == 0;
    }

    internal void Reset()
    {
        _stormActive = false;
        _speedMultiplier = 1f;
        _localPlayer = null;
        _localPlayerOutside = false;
        _nextUpdateTime = 0f;
    }
}
