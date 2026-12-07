using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace SideMic.App.SystemIntegration;

public sealed class TtsVoice
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Culture name such as zh-CN, or empty when the voice doesn't say.</summary>
    public string Language { get; set; } = string.Empty;
    /// <summary>Female, Male or empty.</summary>
    public string Gender { get; set; } = string.Empty;
    /// <summary>windows, or the neural model: kokoro, aishell3, custom.</summary>
    public string Engine { get; set; } = "windows";
    /// <summary>For imported models: the model's name, shown in place of the engine.</summary>
    public string Model { get; set; } = string.Empty;
}

/// <summary>
/// A rendered line. Neural voices have no pitch or volume of their own, so those are applied at
/// playback, the same way a sound's pitch and gain are.
/// </summary>
public sealed record TtsAudio(string Path, double PitchSemitones, float GainDb);

/// <summary>
/// Text to speech with the voices installed in Windows, through SAPI 5 (COM, no extra packages).
/// Both the classic desktop voices and the newer OneCore voices (the ones Windows Settings › Speech
/// installs) are listed. Speech is rendered to a WAV file so it plays through the normal sound path:
/// virtual mic, send fader, monitor.
/// </summary>
public sealed class TtsService
{
    private const string DesktopVoices = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices";
    private const string OneCoreVoices = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices";
    private const int MaxCachedFiles = 200;
    public const int MaxTextLength = 500;

    private readonly string _cacheDirectory;
    private List<TtsVoice>? _voices;

    public NeuralTts Neural { get; }

    public TtsService(string cacheDirectory, NeuralTts neural)
    {
        _cacheDirectory = cacheDirectory;
        Neural = neural;
        Directory.CreateDirectory(_cacheDirectory);
        _ = Task.Run(PruneCache);
    }

    /// <summary>Windows voices, then the voices of the downloaded neural models.</summary>
    public async Task<List<TtsVoice>> GetVoicesAsync(bool refresh = false)
    {
        var windows = await GetWindowsVoicesAsync(refresh);
        return [.. windows, .. Neural.GetVoices()];
    }

    private Task<List<TtsVoice>> GetWindowsVoicesAsync(bool refresh)
    {
        if (!refresh && _voices is not null) return Task.FromResult(_voices);
        return RunSta(() =>
        {
            var list = new List<TtsVoice>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // OneCore first: where a voice exists in both, its OneCore build is the newer one.
            foreach (string category in new[] { OneCoreVoices, DesktopVoices })
            {
                foreach (var token in EnumerateTokens(category))
                {
                    string name = Attribute(token, "Name");
                    if (string.IsNullOrWhiteSpace(name)) name = (string)token.GetDescription(0);
                    if (!seen.Add(ShortName(name))) continue;
                    list.Add(new TtsVoice
                    {
                        Id = (string)token.Id,
                        Name = name,
                        Language = LanguageOf(Attribute(token, "Language")),
                        Gender = Attribute(token, "Gender")
                    });
                }
            }
            _voices = list;
            return list;
        });
    }

    /// <summary>
    /// Renders <paramref name="text"/> to a WAV file and returns its path. The same text, voice and
    /// settings reuse the file made last time, so repeating a phrase is instant.
    /// </summary>
    public async Task<TtsAudio> SynthesizeAsync(string text, string? voiceId, int rate, int pitch, int volume)
    {
        text = text.Trim();
        if (text.Length == 0) throw new ArgumentException(BackendText.L("没有要朗读的文字。", "No text to speak."));
        if (text.Length > MaxTextLength) text = text[..MaxTextLength];
        rate = Math.Clamp(rate, -10, 10);
        pitch = Math.Clamp(pitch, -10, 10);
        volume = Math.Clamp(volume, 0, 100);

        var voices = await GetVoicesAsync();
        if (voices.Count == 0) throw new InvalidOperationException(BackendText.L(
            "这台电脑没有安装可用的语音。请在 Windows 设置 › 时间和语言 › 语音 里添加。",
            "No voices are installed on this PC. Add voices in Windows Settings › Time & language › Speech."));
        var voice = voices.FirstOrDefault(v => v.Id == voiceId) ?? PickDefault(voices);

        if (NeuralTts.IsNeuralVoice(voice.Id))
        {
            // Speed is part of the model's output; pitch and volume are applied when it plays.
            float speed = 1f + rate * 0.05f; // -10..10 -> 0.5..1.5
            string neuralPath = Path.Combine(_cacheDirectory, Hash($"{voice.Id}|{speed}|{text}") + ".wav");
            if (File.Exists(neuralPath))
            {
                File.SetLastWriteTimeUtc(neuralPath, DateTime.UtcNow);
            }
            else
            {
                string partial = neuralPath + ".partial";
                await Neural.SynthesizeToWavAsync(voice.Id, text, speed, partial);
                File.Move(partial, neuralPath, overwrite: true);
            }
            return new TtsAudio(neuralPath, pitch * 0.6, volume <= 0 ? -60f : (float)(20 * Math.Log10(volume / 100.0)));
        }

        string key = Hash($"{voice.Id}|{rate}|{pitch}|{volume}|{text}");
        string path = Path.Combine(_cacheDirectory, key + ".wav");
        if (File.Exists(path))
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return new TtsAudio(path, 0, 0);
        }

        string temp = path + ".partial";
        await RunSta(() =>
        {
            dynamic spVoice = Create("SAPI.SpVoice");
            dynamic stream = Create("SAPI.SpFileStream");
            dynamic format = Create("SAPI.SpAudioFormat");
            format.Type = 22; // SAFT24kHz16BitMono
            stream.Format = format;
            stream.Open(temp, 3 /* SSFMCreateForWrite */, false);
            try
            {
                spVoice.AudioOutputStream = stream;
                spVoice.Voice = FindToken(voice.Id) ?? throw new InvalidOperationException(
                    BackendText.L($"找不到语音：{voice.Name}", $"Voice not found: {voice.Name}"));
                spVoice.Rate = rate;
                spVoice.Volume = volume;
                // SAPI XML: pitch has no property, only markup. The text itself is escaped.
                spVoice.Speak($"<pitch absmiddle=\"{pitch}\">{SecurityElement.Escape(text)}</pitch>", 8 /* SVSFIsXML */);
            }
            finally
            {
                stream.Close();
            }
            return true;
        });
        File.Move(temp, path, overwrite: true);
        return new TtsAudio(path, 0, 0);
    }

    /// <summary>A Chinese voice when there is one (the app's main audience), else the first.</summary>
    public static TtsVoice PickDefault(IReadOnlyList<TtsVoice> voices) =>
        voices.FirstOrDefault(v => v.Engine == "windows" && v.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        ?? voices[0];

    private void PruneCache()
    {
        try
        {
            foreach (var file in new DirectoryInfo(_cacheDirectory).GetFiles("*.wav")
                         .OrderByDescending(f => f.LastWriteTimeUtc)
                         .Skip(MaxCachedFiles))
            {
                file.Delete();
            }
            foreach (var partial in Directory.GetFiles(_cacheDirectory, "*.partial")) File.Delete(partial);
        }
        catch
        {
            // A cache; whatever is left gets another chance next start.
        }
    }

    private static IEnumerable<dynamic> EnumerateTokens(string category)
    {
        dynamic cat = Create("SAPI.SpObjectTokenCategory");
        try
        {
            cat.SetId(category, false);
        }
        catch
        {
            yield break; // Category not present (e.g. no OneCore voices on this edition).
        }
        dynamic tokens = cat.EnumerateTokens();
        int count = tokens.Count;
        for (int i = 0; i < count; i++) yield return tokens.Item(i);
    }

    private static dynamic? FindToken(string id)
    {
        foreach (string category in new[] { OneCoreVoices, DesktopVoices })
        {
            foreach (var token in EnumerateTokens(category))
            {
                if (string.Equals((string)token.Id, id, StringComparison.OrdinalIgnoreCase)) return token;
            }
        }
        return null;
    }

    private static string Attribute(dynamic token, string name)
    {
        try
        {
            return (string?)token.GetAttribute(name) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>"Microsoft Huihui Desktop" and "Microsoft Huihui" are the same speaker.</summary>
    private static string ShortName(string name) =>
        name.Replace(" Desktop", string.Empty, StringComparison.OrdinalIgnoreCase).Split(" - ")[0].Trim();

    /// <summary>SAPI gives hex LCIDs, sometimes several ("804;409"): take the first.</summary>
    internal static string LanguageOf(string lcids)
    {
        string first = lcids.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        if (!int.TryParse(first, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int lcid)) return string.Empty;
        try
        {
            return CultureInfo.GetCultureInfo(lcid).Name;
        }
        catch (CultureNotFoundException)
        {
            return string.Empty;
        }
    }

    private static dynamic Create(string progId) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(progId, throwOnError: true)!)!;

    private static string Hash(string s) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();

    /// <summary>SAPI is apartment-threaded; give each job its own STA thread so callers can stay async.</summary>
    private static Task<T> RunSta<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(work());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "SideMic TTS"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
