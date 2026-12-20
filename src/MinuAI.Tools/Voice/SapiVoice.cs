using System.Runtime.InteropServices;
using System.Speech.Recognition;

namespace MinuAI.Tools.Voice;

public sealed record SpeechResult(bool Ok, string Text, float Confidence, string Recognizer, string Error);

/// <summary>
/// Windows SAPI through COM. Text-to-speech works offline and writes a WAV.
/// Speech-to-text runs locally through the installed SAPI recognizers
/// (System.Speech); nothing leaves the machine, and a missing language pack
/// is reported as an explicit error instead of a silent failure.
/// </summary>
public static class SapiVoice
{
    public static bool Available()
    {
        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice");
            return type is not null;
        }
        catch
        {
            return false;
        }
    }

    public static List<string> Voices()
    {
        var list = new List<string>();
        dynamic? voice = null;
        try
        {
            voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!);
            dynamic tokens = voice!.GetVoices();
            for (var i = 0; i < tokens.Count; i++)
                list.Add((string)tokens.Item(i).GetDescription());
        }
        catch
        {
            // no SAPI
        }
        finally
        {
            Release(voice);
        }
        return list;
    }

    public static List<string> Recognizers()
    {
        var list = new List<string>();
        dynamic? recognizer = null;
        try
        {
            recognizer = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpInProcRecognizer")!);
            dynamic tokens = recognizer!.GetRecognizers();
            for (var i = 0; i < tokens.Count; i++)
                list.Add((string)tokens.Item(i).GetDescription());
        }
        catch
        {
            // no SAPI
        }
        finally
        {
            Release(recognizer);
        }
        return list;
    }

    public static bool PersianRecognizerInstalled() =>
        Recognizers().Any(name =>
            name.Contains("Persian", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Farsi", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("fa-IR", StringComparison.OrdinalIgnoreCase));

    /// <summary>Culture names of the recognizers System.Speech can actually load.</summary>
    public static List<string> RecognizerCultures()
    {
        try
        {
            return SpeechRecognitionEngine.InstalledRecognizers()
                .Select(info => info.Culture.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static RecognizerInfo? PickRecognizer(string? culture)
    {
        IReadOnlyList<RecognizerInfo> all;
        try
        {
            all = SpeechRecognitionEngine.InstalledRecognizers();
        }
        catch
        {
            return null;
        }
        if (all.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(culture))
        {
            var wanted = culture.Trim();
            var exact = all.FirstOrDefault(info =>
                string.Equals(info.Culture.Name, wanted, StringComparison.OrdinalIgnoreCase));
            if (exact is not null) return exact;
            var language = all.FirstOrDefault(info =>
                string.Equals(info.Culture.TwoLetterISOLanguageName, wanted,
                    StringComparison.OrdinalIgnoreCase));
            if (language is not null) return language;
        }
        return all.FirstOrDefault(info => info.Culture.Name.StartsWith("fa", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(info => info.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            ?? all[0];
    }

    /// <summary>Transcribes a WAV file with the best installed recognizer.</summary>
    public static SpeechResult RecognizeFile(string wavPath, string? culture = null, int maxSeconds = 60)
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            return new SpeechResult(false, "", 0, "", "wav_missing");
        var info = PickRecognizer(culture);
        if (info is null) return new SpeechResult(false, "", 0, "", "no_recognizer");
        try
        {
            using var engine = new SpeechRecognitionEngine(info);
            engine.LoadGrammar(new DictationGrammar());
            engine.SetInputToWaveFile(wavPath);
            var result = engine.Recognize(TimeSpan.FromSeconds(Math.Clamp(maxSeconds, 1, 300)));
            return result is null
                ? new SpeechResult(false, "", 0, info.Name, "no_speech")
                : new SpeechResult(true, result.Text, result.Confidence, info.Name, "");
        }
        catch (Exception ex)
        {
            return new SpeechResult(false, "", 0, info.Name, ex.Message);
        }
    }

    /// <summary>Records from the default microphone and transcribes the first phrase.</summary>
    public static SpeechResult RecognizeMicrophone(string? culture = null, int maxSeconds = 15)
    {
        var info = PickRecognizer(culture);
        if (info is null) return new SpeechResult(false, "", 0, "", "no_recognizer");
        try
        {
            using var engine = new SpeechRecognitionEngine(info);
            engine.LoadGrammar(new DictationGrammar());
            engine.SetInputToDefaultAudioDevice();
            var result = engine.Recognize(TimeSpan.FromSeconds(Math.Clamp(maxSeconds, 1, 120)));
            return result is null
                ? new SpeechResult(false, "", 0, info.Name, "no_speech")
                : new SpeechResult(true, result.Text, result.Confidence, info.Name, "");
        }
        catch (Exception ex)
        {
            // SAPI reports a missing capture device as a generic COM error.
            var message = ex.Message.Contains("data item", StringComparison.OrdinalIgnoreCase) ||
                          ex.Message.Contains("audio device", StringComparison.OrdinalIgnoreCase) ||
                          ex.Message.Contains("No audio", StringComparison.OrdinalIgnoreCase)
                ? "no_audio_device"
                : ex.Message;
            return new SpeechResult(false, "", 0, info.Name, message);
        }
    }

    public static void Speak(string text)
    {
        dynamic? voice = null;
        try
        {
            voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")
                ?? throw new InvalidOperationException("sapi_unavailable"));
            voice!.Speak(text, 0);
        }
        finally
        {
            Release(voice);
        }
    }

    /// <summary>Renders speech to a WAV file and returns its path.</summary>
    public static string SpeakToWav(string text, string path)
    {
        dynamic? voice = null;
        dynamic? stream = null;
        try
        {
            voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")
                ?? throw new InvalidOperationException("sapi_unavailable"));
            stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!);
            stream!.Open(path, 3, false);
            voice!.AudioOutputStream = stream;
            voice.Speak(text, 0);
            stream.Close();
            return path;
        }
        finally
        {
            Release(stream);
            Release(voice);
        }
    }

    private static void Release(object? value)
    {
        if (value is null) return;
        try
        {
            if (Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }
        catch
        {
            // ignore
        }
    }
}
