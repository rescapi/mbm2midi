namespace Mbm2Midi;

public enum CapturedEventType
{
    NoteOn,
    NoteOff,
    InstrumentChangeAudio,
    InstrumentChangeMusic,
    VolumeChange,
    TempoChange,
    PitchBend,
    NoteLink,
    DrumHit,
    AdpcmHit,
    Sustain,
    StereoChange
}

/// <summary>
/// A MIDI-relevant event captured during simulation.
/// Value1/Value2 meaning depends on Type:
///   NoteOn: Value1=note (1-96), Value2=unused
///   NoteOff: Value1=unused
///   InstrumentChangeAudio: Value1=instrument index (1-16)
///   InstrumentChangeMusic: Value1=instrument index (1-16)
///   VolumeChange: Value1=volume (0-62, 0=loud)
///   TempoChange: Value1=speed
///   PitchBend: Value1=bend value (signed)
///   NoteLink: Value1=new note (1-96)
///   DrumHit: Value1=drum bits (FM), Value2=PSG drum index
///   AdpcmHit: Value1=sample number (1-14)
///   Sustain: (no values)
///   StereoChange: Value1=new stereo setting
/// </summary>
public record struct CapturedEvent(long Tick, int Channel, CapturedEventType Type, int Value1, int Value2);

/// <summary>
/// Simulates MBM playback tick-by-tick without audio generation.
/// Captures MIDI-relevant events for later conversion.
/// </summary>
public class MbmSimulator
{
    private readonly MBMFile mbmFile;
    private readonly string chipSelection;
    private readonly List<CapturedEvent> events = new();

    // Channel state
    private readonly int[] lastNoteAudio = new int[MbmConstants.NumChannels];
    private readonly int[] lastNoteMusic = new int[MbmConstants.NumChannels];
    private readonly int[] lastInstrumentAudio = new int[MbmConstants.NumChannels];
    private readonly int[] lastInstrumentMusic = new int[MbmConstants.NumChannels];
    private readonly int[] frequencyMode = new int[MbmConstants.NumChannels];
    private readonly int[] pitchBendValue = new int[MbmConstants.NumChannels];
    private readonly int[] reverbValue = new int[MbmConstants.NumChannels];
    private readonly byte[] stereoSettings = new byte[10];
    private readonly byte[] stepBuffer = new byte[MbmConstants.StepBufferSize];
    private readonly bool[] noteIsOn = new bool[MbmConstants.NumChannels];

    private int speed;
    private int speedCount;
    private int position;
    private int step;
    private int transposeValue;

    private int patternDataIndex;
    private byte[] currentPatternData = Array.Empty<byte>();

    private long currentTick;

    public IReadOnlyList<CapturedEvent> Events => events;

    public MbmSimulator(MBMFile mbmFile, string chipSelection)
    {
        this.mbmFile = mbmFile;
        this.chipSelection = chipSelection;
    }

    public void Simulate(bool verbose)
    {
        events.Clear();
        Initialize();

        // Safety limit to prevent infinite loops
        const int maxTicks = 500_000;

        while (currentTick < maxTicks)
        {
            if (!Update())
                break;
            currentTick++;
        }

        if (verbose)
        {
            Console.WriteLine($"Simulation completed: {currentTick} ticks, {events.Count} events captured");
        }
    }

    private void Initialize()
    {
        Array.Copy(mbmFile.Header.ChannelChipSet, stereoSettings, 10);
        ApplyGlobalChipModeOverrides();
        ApplyChipSelectionOverrides();

        for (int channel = 0; channel < MbmConstants.NumChannels; channel++)
        {
            frequencyMode[channel] = MbmConstants.FrequencyModeNormal;
            pitchBendValue[channel] = 0;
            reverbValue[channel] = mbmFile.Header.StartReverb[channel];
            lastNoteAudio[channel] = 0;
            lastNoteMusic[channel] = 0;
            noteIsOn[channel] = false;

            int audioInstrument = mbmFile.Header.StartInstrumentsAudio[channel];
            if (IsAudioChannelActive(channel) && audioInstrument >= 1 && audioInstrument <= 16)
            {
                lastInstrumentAudio[channel] = audioInstrument;
                events.Add(new CapturedEvent(0, channel, CapturedEventType.InstrumentChangeAudio, audioInstrument, 0));
            }

            if ((channel < MbmConstants.FirstDrumChannel || !mbmFile.Header.IsDrumMode) && IsMusicChannelActive(channel))
            {
                int musicInstrument = mbmFile.Header.StartInstrumentsMusic[channel];
                if (musicInstrument >= 1 && musicInstrument <= 16)
                {
                    lastInstrumentMusic[channel] = musicInstrument;
                    events.Add(new CapturedEvent(0, channel, CapturedEventType.InstrumentChangeMusic, musicInstrument, 0));
                }

                int initialVolume = GetInitialMusicVolume(channel, musicInstrument);
                if (initialVolume > 0)
                {
                    events.Add(new CapturedEvent(0, channel, CapturedEventType.VolumeChange, initialVolume, 0));
                }
            }
        }

        transposeValue = MbmConstants.DefaultTranspose;
        speed = mbmFile.Header.StartTempo;
        if (speed < 1) speed = 1;
        speedCount = speed - 1;
        position = MbmConstants.MaxPosition;
        step = MbmConstants.MaxStep;
        currentTick = 0;

        Array.Clear(stepBuffer);

        events.Add(new CapturedEvent(0, -1, CapturedEventType.TempoChange, speed, 0));
    }

    private int GetInitialMusicVolume(int channel, int musicInstrument)
    {
        if (musicInstrument < 1 || musicInstrument > 16) return 0;

        int opllVolume = mbmFile.Header.InstrumentListMusic[musicInstrument - 1].Volume; // 0-15
        int mbmVolume = opllVolume * 4; // scale to 0-60
        if (mbmVolume > 62) mbmVolume = 62;
        return mbmVolume;
    }

    private void ApplyGlobalChipModeOverrides()
    {
        switch (mbmFile.Header.GlobalChipMode)
        {
            case 0: // MSX-Audio only
                for (int i = 0; i < stereoSettings.Length; i++)
                    stereoSettings[i] = MbmConstants.ChannelAudio;
                break;
            case 1: // MSX-Music only
                for (int i = 0; i < MbmConstants.NumChannels; i++)
                {
                    if (mbmFile.Header.IsDrumMode && i >= MbmConstants.FirstDrumChannel)
                        stereoSettings[i] = 0;
                    else
                        stereoSettings[i] = MbmConstants.ChannelMusic;
                }
                stereoSettings[9] = MbmConstants.ChannelMusic;
                break;
            default:
                break;
        }
    }

    private void ApplyChipSelectionOverrides()
    {
        switch (chipSelection)
        {
            case "msx-audio":
                for (int i = 0; i < stereoSettings.Length; i++)
                    stereoSettings[i] = MbmConstants.ChannelAudio;
                break;
            case "msx-music":
                for (int i = 0; i < MbmConstants.NumChannels; i++)
                {
                    if (mbmFile.Header.IsDrumMode && i >= MbmConstants.FirstDrumChannel)
                        stereoSettings[i] = 0;
                    else
                        stereoSettings[i] = MbmConstants.ChannelMusic;
                }
                stereoSettings[9] = MbmConstants.ChannelMusic;
                break;
            case "stereo":
            default:
                break;
        }
    }

    private bool Update()
    {
        HandleFrequencyMode();

        speedCount++;
        if (speedCount >= speed)
        {
            speedCount = 0;

            // Execute step buffer events
            for (int channel = 0; channel < MbmConstants.NumChannels; channel++)
            {
                if (stepBuffer[channel] != 0)
                    ProcessChannelEvent(channel);
            }

            // Play FM/PSG drum
            PlayMusicDrum();

            // Play ADPCM samples
            int sampleNumber = stepBuffer[MbmConstants.DrumChannel] >> 4;
            if (sampleNumber > 0 && sampleNumber <= 14)
            {
                if (IsAnyAudioChannelActive())
                {
                    events.Add(new CapturedEvent(currentTick, -1, CapturedEventType.AdpcmHit, sampleNumber, 0));
                }
            }

            // Handle command channel
            if (stepBuffer[MbmConstants.CommandChannel] != 0)
                ProcessCommand();
        }
        else if (speedCount == speed - 1)
        {
            step++;
            if (step > MbmConstants.MaxStep)
            {
                step = 0;
                if (!NextSongPosition())
                    return false;
            }

            // Decrunch next step line
            DecrunchNextStep();

            // Process note-on events (prepare notes with transpose)
            for (int channel = 0; channel < MbmConstants.NumChannels; channel++)
            {
                if (stepBuffer[channel] != 0 && stepBuffer[channel] <= MbmConstants.NoteOn)
                {
                    frequencyMode[channel] = MbmConstants.FrequencyModeNormal;

                    if (IsAudioChannelActive(channel))
                        TransposeNote(channel, lastNoteAudio);
                    if (IsMusicChannelActive(channel))
                        TransposeNote(channel, lastNoteMusic);
                }
            }
        }

        return true;
    }

    private bool NextSongPosition()
    {
        if (position < mbmFile.Header.SongLength)
        {
            position++;
        }
        else
        {
            if (position != MbmConstants.MaxPosition)
            {
                // We've played through the song - stop regardless of loop setting
                // (for MIDI export, we play through exactly once)
                return false;
            }
            // First time (coming from rewind/init where position=255) - start from 0
            position = 0;
        }

        var patternSpan = mbmFile.GetPatternDataForPosition(position);
        if (patternSpan.Length > 0)
        {
            currentPatternData = patternSpan.ToArray();
            patternDataIndex = 0;
        }

        return true;
    }

    private void DecrunchNextStep()
    {
        int column = 0;
        while (column < MbmConstants.StepBufferSize && patternDataIndex < currentPatternData.Length)
        {
            byte value = currentPatternData[patternDataIndex++];
            if (value >= 0xF3)
            {
                int count = value - 0xF2;
                for (int fill = 0; fill < count && column < MbmConstants.StepBufferSize; fill++)
                    stepBuffer[column++] = 0;
            }
            else
            {
                stepBuffer[column++] = value;
            }
        }
        while (column < MbmConstants.StepBufferSize)
            stepBuffer[column++] = 0;
    }

    private int TransposeNote(int channel, int[] noteArray)
    {
        int note = stepBuffer[channel] + transposeValue;
        if (note > MbmConstants.NoteOn + MbmConstants.DefaultTranspose)
            note -= MbmConstants.NoteOn;
        else if (note < MbmConstants.DefaultTranspose + 1)
            note += MbmConstants.NoteOn;
        note -= MbmConstants.DefaultTranspose;
        noteArray[channel] = note;
        return note;
    }

    private void ProcessChannelEvent(int channel)
    {
        int value = stepBuffer[channel];

        if (value <= MbmConstants.NoteOn)
            NoteOnEvent(channel);
        else if (value == MbmConstants.NoteOff)
            NoteOffEvent(channel);
        else if (value < MbmConstants.VolumeChange)
            InstrumentChangeEvent(channel);
        else if (value < MbmConstants.StereoSet)
            VolumeChangeEvent(channel);
        else if (value < MbmConstants.NoteLink)
            StereoChangeEvent(channel);
        else if (value < MbmConstants.Pitch)
            NoteLinkEvent(channel);
        else if (value < MbmConstants.BrightnessNegative)
            PitchEvent(channel);
        else if (value < MbmConstants.Reverb)
        {
            // Brightness negative - OPL only, skip for MIDI
        }
        else if (value < MbmConstants.BrightnessPositive)
            ReverbChangeEvent(channel);
        else if (value < MbmConstants.Sustain)
        {
            // Brightness positive - OPL only, skip for MIDI
        }
        else if (value == MbmConstants.Sustain)
            SustainEvent(channel);
        else
            ModulationEvent(channel);
    }

    private void NoteOnEvent(int channel)
    {
        // Emit note-off for previous note if still on
        if (noteIsOn[channel])
            events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.NoteOff, 0, 0));

        // Determine the note - use audio or music note depending on which chip is active
        int note;
        if (IsAudioChannelActive(channel))
            note = lastNoteAudio[channel];
        else
            note = lastNoteMusic[channel];

        if (note >= 1 && note <= 96)
        {
            events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.NoteOn, note, 0));
            noteIsOn[channel] = true;
        }
    }

    private void NoteOffEvent(int channel)
    {
        frequencyMode[channel] = MbmConstants.FrequencyModeNormal;
        if (noteIsOn[channel])
        {
            events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.NoteOff, 0, 0));
            noteIsOn[channel] = false;
        }
    }

    private void InstrumentChangeEvent(int channel)
    {
        frequencyMode[channel] = MbmConstants.FrequencyModeNormal;
        int instrument = stepBuffer[channel] - MbmConstants.InstrumentChange + 1;

        if (IsAudioChannelActive(channel))
        {
            lastInstrumentAudio[channel] = instrument;
            events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.InstrumentChangeAudio, instrument, 0));
        }
        if (IsMusicChannelActive(channel))
        {
            lastInstrumentMusic[channel] = instrument;
            events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.InstrumentChangeMusic, instrument, 0));

            int musicVolume = GetInitialMusicVolume(channel, instrument);
            if (musicVolume > 0)
            {
                events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.VolumeChange, musicVolume, 0));
            }
        }
    }

    private void VolumeChangeEvent(int channel)
    {
        int volume = stepBuffer[channel] - MbmConstants.VolumeChange; // 0-62, 0=loud
        events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.VolumeChange, volume, 0));
    }

    private void StereoChangeEvent(int channel)
    {
        frequencyMode[channel] = MbmConstants.FrequencyModeNormal;
        int newStereo = stepBuffer[channel] - MbmConstants.StereoSet + 1;
        stereoSettings[channel] = (byte)newStereo;
        events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.StereoChange, newStereo, 0));
    }

    private void NoteLinkEvent(int channel)
    {
        int link = stepBuffer[channel] - 189;
        lastNoteAudio[channel] += link;
        lastNoteMusic[channel] += link;

        int note = IsAudioChannelActive(channel) ? lastNoteAudio[channel] : lastNoteMusic[channel];
        if (note >= 1 && note <= 96)
            events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.NoteLink, note, 0));
    }

    private void PitchEvent(int channel)
    {
        int value = stepBuffer[channel] - 208;
        frequencyMode[channel] = MbmConstants.FrequencyModePitchBend;
        pitchBendValue[channel] = value > 127 ? value - 256 : value;
        events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.PitchBend, pitchBendValue[channel], 0));
    }

    private void ReverbChangeEvent(int channel)
    {
        reverbValue[channel] = stepBuffer[channel] - 227;
    }

    private void SustainEvent(int channel)
    {
        frequencyMode[channel] = MbmConstants.FrequencyModeNormal;
        events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.Sustain, 0, 0));
        // Sustain effectively releases the note with sustain pedal behavior
        noteIsOn[channel] = false;
    }

    private void ModulationEvent(int channel)
    {
        frequencyMode[channel] = MbmConstants.FrequencyModeModulation;
        // Modulation is handled by HandleFrequencyMode each tick
    }

    private void HandleFrequencyMode()
    {
        for (int channel = 0; channel < MbmConstants.NumChannels; channel++)
        {
            if (frequencyMode[channel] == MbmConstants.FrequencyModePitchBend)
            {
                // Pitch bend applies continuously every tick (cumulative slide)
                // Emit every 3rd tick to reduce MIDI event count while preserving the slide
                if (currentTick % 3 == 0)
                {
                    // Value1 = per-tick bend * 3 (accumulated over 3 ticks)
                    events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.PitchBend, pitchBendValue[channel] * 3, 0));
                }
            }
            else if (frequencyMode[channel] >= MbmConstants.FrequencyModeModulation)
            {
                int modIndex = frequencyMode[channel] - MbmConstants.FrequencyModeModulation;
                int modValue = MbmConstants.ModulationValues[modIndex];
                events.Add(new CapturedEvent(currentTick, channel, CapturedEventType.PitchBend, modValue, 0));

                frequencyMode[channel]++;
                if (frequencyMode[channel] >= MbmConstants.FrequencyModeModulation + MbmConstants.ModulationValues.Length)
                    frequencyMode[channel] = MbmConstants.FrequencyModeModulation;
            }
        }
    }

    private void PlayMusicDrum()
    {
        int data = stepBuffer[MbmConstants.DrumChannel] & 0x0F;
        if (data == 0) return;

        int value = mbmFile.Header.DrumSetupMusicPsg[data - 1];
        bool musicActive = (stereoSettings[9] & MbmConstants.ChannelMusic) != 0;

        // FM drum in drum mode
        int fmBits = 0;
        if (mbmFile.Header.IsDrumMode && musicActive)
        {
            fmBits = value & 0x1F;
        }

        // PSG drum
        int psgDrum = 0;
        if (value >= 0x20 && musicActive)
        {
            psgDrum = (((value << 3) | (value >> 5)) & 0x07);
        }

        if (fmBits != 0 || psgDrum != 0)
        {
            events.Add(new CapturedEvent(currentTick, -1, CapturedEventType.DrumHit, fmBits, psgDrum));
        }
    }

    private void ProcessCommand()
    {
        int cmd = stepBuffer[MbmConstants.CommandChannel];

        if (cmd <= MbmConstants.CommandTempo)
        {
            speed = (MbmConstants.CommandTempo + 2) - cmd;
            events.Add(new CapturedEvent(currentTick, -1, CapturedEventType.TempoChange, speed, 0));
        }
        else if (cmd == MbmConstants.CommandPatternEnd)
        {
            step = MbmConstants.MaxStep;
        }
        else if (cmd < MbmConstants.CommandStatusByte)
        {
            // Drum set music command - changes drum frequencies, not relevant for MIDI
        }
        else if (cmd < MbmConstants.CommandTranspose)
        {
            // Status byte - not used
        }
        else
        {
            // Transpose command
            transposeValue = cmd - (55 - 48);
        }
    }

    private bool IsAudioChannelActive(int channel)
    {
        return (stereoSettings[channel] & MbmConstants.ChannelAudio) != 0;
    }

    private bool IsMusicChannelActive(int channel)
    {
        bool active = (stereoSettings[channel] & MbmConstants.ChannelMusic) != 0;
        if (mbmFile.Header.IsDrumMode)
            active = active && channel < MbmConstants.FirstDrumChannel;
        return active;
    }

    private bool IsAnyAudioChannelActive()
    {
        for (int channel = 0; channel < MbmConstants.NumChannels; channel++)
        {
            if (IsAudioChannelActive(channel))
                return true;
        }
        return false;
    }
}
