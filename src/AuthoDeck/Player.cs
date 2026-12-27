using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace AuthoDeck;

public static class Player
{
    public static void ListDevices()
    {
        using var engine = new MiniAudioEngine();
        engine.UpdateAudioDevicesInfo();
        for (var i = 0; i < engine.PlaybackDevices.Length; i++)
            Console.WriteLine($"  {i}  {engine.PlaybackDevices[i].Name}{(engine.PlaybackDevices[i].IsDefault ? "  (default)" : "")}");
    }

    public static void Play(float[] stereo, MixScore score, int? deviceIndex)
    {
        using var engine = new MiniAudioEngine();
        engine.UpdateAudioDevicesInfo();
        if (engine.PlaybackDevices.Length == 0) throw new InvalidOperationException("No audio output was found.");
        if (deviceIndex is { } n && (n < 0 || n >= engine.PlaybackDevices.Length))
            throw new ArgumentException($"There is no output {n}. Use --devices to see the list.");

        var format = new AudioFormat { Format = SampleFormat.F32, Channels = 2, SampleRate = DeckMixer.SampleRate, Layout = ChannelLayout.Stereo };
        DeviceInfo? device = deviceIndex is { } index ? engine.PlaybackDevices[index] : null;
        using AudioPlaybackDevice output = engine.InitializePlaybackDevice(device, format);
        using var source = new RawDataProvider(stereo, DeckMixer.SampleRate);
        using var player = new SoundPlayer(engine, format, source);
        using var ended = new ManualResetEventSlim();
        player.PlaybackEnded += (_, _) => ended.Set();
        ConsoleCancelEventHandler stop = (_, e) => { e.Cancel = true; ended.Set(); };
        Console.CancelKeyPress += stop;
        output.MasterMixer.AddComponent(player);
        output.Start();
        player.Play();

        var next = 0;
        var track = 0;
        var moves = score.Moves.OrderBy(m => m.Beat).ToList();
        while (!ended.Wait(50))
        {
            var beat = score.BeatAt(player.Time);
            for (; track < score.Tracks.Count && beat >= score.Tracks[track].FromBeat; track++)
                Console.WriteLine($"\r  beat {score.Tracks[track].FromBeat,4:0}  Deck {score.Tracks[track].Deck} plays {score.Tracks[track].Name}".PadRight(100));
            while (next < moves.Count && beat >= moves[next].Beat)
            {
                var m = moves[next++];
                Console.WriteLine($"\r  beat {m.Beat,4:0}  {m.Control,-12} {m.From:0.0} -> {m.To:0.0}  {m.Say}".PadRight(100));
            }
            Console.Write($"\r  beat {Math.Min(beat, score.Beats),3:0} of {score.Beats:0}   deck 1 {Bar("ch1.fader")} bass {Bar("ch1.eq_low", 2)}   deck 2 {Bar("ch2.fader")} bass {Bar("ch2.eq_low", 2)} ");

            string Bar(string control, double scale = 1)
            {
                var filled = (int)Math.Round(Math.Clamp(score.ValueAt(control, beat) * scale, 0, 1) * 6);
                return new string('#', filled) + new string('.', 6 - filled);
            }
        }
        Console.WriteLine();
        Console.CancelKeyPress -= stop;
        output.Stop();
        output.MasterMixer.RemoveComponent(player);
    }
}
