using RelicEngine.Resources;

namespace RelicEngine.Media;

public interface IAudioSystem
{
    Resource? Waves { get; }
    Resource? GetWaves(int peerId) => peerId == 0 ? Waves : null;
    float Volume { get; set; }

    bool Initialize(int sampleRate);
}
