using SideMic.App.Models;

namespace SideMic.App.Audio;

/// <summary>
/// Picks a random clip from a shared-hotkey or category pool while avoiding repeating the
/// previous draw whenever the pool has at least two options.
/// </summary>
public sealed class RandomPoolPicker
{
    private readonly object _lock = new();
    private readonly Dictionary<string, string> _lastPickedByPool = new(StringComparer.OrdinalIgnoreCase);

    public SoundClip? Pick(string poolKey, IReadOnlyList<SoundClip> candidates, Random? rng = null)
    {
        if (candidates.Count == 0) return null;

        lock (_lock)
        {
            if (candidates.Count == 1)
            {
                _lastPickedByPool[poolKey] = candidates[0].Id;
                return candidates[0];
            }

            _lastPickedByPool.TryGetValue(poolKey, out var lastId);
            var available = new List<SoundClip>(candidates.Count);
            foreach (var c in candidates)
            {
                if (!string.Equals(c.Id, lastId, StringComparison.Ordinal))
                {
                    available.Add(c);
                }
            }

            if (available.Count == 0)
            {
                available.AddRange(candidates);
            }

            int idx = (rng ?? Random.Shared).Next(available.Count);
            var chosen = available[idx];
            _lastPickedByPool[poolKey] = chosen.Id;
            return chosen;
        }
    }
}
