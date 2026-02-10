using Melanchall.DryWetMidi.Core;

namespace Mbm2Midi;

/// <summary>
/// Orchestrates the MBM to MIDI conversion process.
/// </summary>
public class MbmToMidiConverter
{
    public string InputPath { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public int UpdateHz { get; set; } = 60;
    public string ChipSelection { get; set; } = "stereo";
    public bool Verbose { get; set; }

    public void Convert()
    {
        // 1. Load MBM file
        if (Verbose) Console.WriteLine($"Loading: {InputPath}");
        var mbmFile = MBMFile.Load(InputPath);

        PrintSongInfo(mbmFile);

        // 2. Simulate playback
        if (Verbose) Console.WriteLine("Simulating playback...");
        var simulator = new MbmSimulator(mbmFile, ChipSelection);
        simulator.Simulate(Verbose);

        // 3. Build MIDI
        if (Verbose) Console.WriteLine("Building MIDI file...");
        var builder = new MidiBuilder(mbmFile, UpdateHz, ChipSelection, Verbose);
        var midiFile = builder.Build(simulator.Events);

        // 4. Write output
        midiFile.Write(OutputPath, overwriteFile: true, settings: new WritingSettings
        {
            TextEncoding = System.Text.Encoding.ASCII
        });

        Console.WriteLine($"Written: {OutputPath}");

        // 5. Summary
        PrintSummary(simulator, midiFile);
    }

    private void PrintSongInfo(MBMFile mbmFile)
    {
        Console.WriteLine($"Song: {mbmFile.Header.TrackName}");
        Console.WriteLine($"Length: {mbmFile.Header.SongLength + 1} positions");
        Console.WriteLine($"Tempo: {mbmFile.Header.StartTempo} (speed)");
        Console.WriteLine($"Mode: {(mbmFile.IsEditMode ? "Edit" : "User")}");
        Console.WriteLine($"Drum mode: {(mbmFile.Header.IsDrumMode ? "Yes" : "No")}");
        Console.WriteLine($"Chip mode: {mbmFile.Header.GlobalChipMode switch { 0 => "MSX-Audio", 1 => "MSX-Music", _ => "Stereo" }}");
        Console.WriteLine($"Loop: {(mbmFile.Header.LoopPosition == MbmConstants.MaxPosition ? "Off" : $"Position {mbmFile.Header.LoopPosition}")}");

        if (!string.IsNullOrEmpty(mbmFile.Header.SampleKitName))
            Console.WriteLine($"Sample kit: {mbmFile.Header.SampleKitName}");

        if (Verbose)
        {
            Console.WriteLine();
            Console.WriteLine("Instruments (MSX-Audio):");
            for (int instrumentIndex = 0; instrumentIndex < 16; instrumentIndex++)
            {
                byte[] voiceData = new byte[9];
                for (int byteIndex = 0; byteIndex < 9; byteIndex++)
                    voiceData[byteIndex] = mbmFile.Header.VoiceDataAudio[instrumentIndex, byteIndex];

                string? name = MbmConstants.LookupAudioVoiceName(voiceData);
                bool allZero = voiceData.All(b => b == 0);
                if (!allZero)
                {
                    int gmProgram = InstrumentMapper.MapAudioInstrument(mbmFile, instrumentIndex + 1);
                    Console.WriteLine($"  {instrumentIndex + 1,2}: {name ?? "Custom"} -> GM {gmProgram} ({InstrumentMapper.GetGmProgramName(gmProgram)})");
                }
            }

            Console.WriteLine("Instruments (MSX-Music):");
            for (int instrumentIndex = 0; instrumentIndex < 16; instrumentIndex++)
            {
                int opllPreset = mbmFile.Header.InstrumentListMusic[instrumentIndex].Instrument;
                int volume = mbmFile.Header.InstrumentListMusic[instrumentIndex].Volume;
                if (opllPreset > 0 || volume > 0)
                {
                    int gmProgram = InstrumentMapper.MapMusicInstrument(mbmFile, instrumentIndex + 1);
                    Console.WriteLine($"  {instrumentIndex + 1,2}: OPLL {opllPreset} (vol {volume}) -> GM {gmProgram} ({InstrumentMapper.GetGmProgramName(gmProgram)})");
                }
            }

            Console.WriteLine($"\nChannel chip assignments:");
            for (int channel = 0; channel < 10; channel++)
            {
                int chipSet = mbmFile.Header.ChannelChipSet[channel];
                string chipName = chipSet switch
                {
                    1 => "Audio",
                    2 => "Music",
                    3 => "Stereo",
                    _ => $"Unknown ({chipSet})"
                };
                Console.WriteLine($"  Ch {channel}: {chipName} (start audio={mbmFile.Header.StartInstrumentsAudio[Math.Min(channel, 8)]}, music={mbmFile.Header.StartInstrumentsMusic[Math.Min(channel, 8)]})");
            }
            Console.WriteLine();
        }
    }

    private void PrintSummary(MbmSimulator simulator, MidiFile midiFile)
    {
        int trackCount = midiFile.Chunks.OfType<TrackChunk>().Count();
        int totalEvents = midiFile.Chunks.OfType<TrackChunk>().Sum(track => track.Events.Count);
        Console.WriteLine($"MIDI: {trackCount} tracks, {totalEvents} events");
    }

}
