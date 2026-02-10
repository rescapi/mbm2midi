namespace Mbm2Midi;

/// <summary>
/// Maps MBM FM drum bits and ADPCM sample numbers to GM percussion note numbers.
/// GM percussion is on MIDI channel 9 (0-indexed).
/// </summary>
public static class DrumMapper
{
    /// <summary>
    /// Maps FM drum bits (from OPLL rhythm mode) to GM percussion notes.
    /// Multiple bits can be set simultaneously.
    /// </summary>
    public static IEnumerable<int> MapFmDrumBits(int fmBits)
    {
        if ((fmBits & 0x10) != 0) yield return 36; // BD -> Bass Drum 1
        if ((fmBits & 0x08) != 0) yield return 38; // SD -> Acoustic Snare
        if ((fmBits & 0x04) != 0) yield return 45; // TOM -> Low Tom
        if ((fmBits & 0x02) != 0) yield return 49; // CYM -> Crash Cymbal 1
        if ((fmBits & 0x01) != 0) yield return 42; // HH -> Closed Hi-Hat
    }

    /// <summary>
    /// Maps PSG drum index (1-7) to GM percussion notes.
    /// PSG drums are noise-based approximations.
    /// </summary>
    public static int MapPsgDrum(int psgIndex)
    {
        return psgIndex switch
        {
            1 => 36, // Bass drum (low tone + noise)
            2 => 38, // Snare (higher noise)
            3 => 42, // Hi-hat (short noise)
            4 => 45, // Low tom
            5 => 47, // Mid tom
            6 => 49, // Cymbal (longest noise)
            7 => 39, // Hand clap (short noise)
            _ => 38, // Default to snare
        };
    }

    /// <summary>
    /// Maps ADPCM sample number (1-14) to GM percussion notes.
    /// These are generic mappings since actual samples vary per MBK kit.
    /// </summary>
    public static int MapAdpcmSample(int sampleNumber)
    {
        return sampleNumber switch
        {
            1 => 36,  // Bass Drum 1
            2 => 38,  // Acoustic Snare
            3 => 42,  // Closed Hi-Hat
            4 => 46,  // Open Hi-Hat
            5 => 49,  // Crash Cymbal 1
            6 => 51,  // Ride Cymbal 1
            7 => 45,  // Low Tom
            8 => 47,  // Low-Mid Tom
            9 => 50,  // High Tom
            10 => 52, // Chinese Cymbal
            11 => 53, // Ride Bell
            12 => 54, // Tambourine
            13 => 55, // Splash Cymbal
            14 => 56, // Cowbell
            _ => 38,  // Default to snare
        };
    }

    /// <summary>
    /// Gets a human-readable name for a GM percussion note.
    /// </summary>
    public static string GetPercussionName(int note)
    {
        return note switch
        {
            36 => "Bass Drum 1",
            38 => "Acoustic Snare",
            39 => "Hand Clap",
            42 => "Closed Hi-Hat",
            45 => "Low Tom",
            46 => "Open Hi-Hat",
            47 => "Low-Mid Tom",
            49 => "Crash Cymbal 1",
            50 => "High Tom",
            51 => "Ride Cymbal 1",
            52 => "Chinese Cymbal",
            53 => "Ride Bell",
            54 => "Tambourine",
            55 => "Splash Cymbal",
            56 => "Cowbell",
            _ => $"Percussion {note}",
        };
    }
}
