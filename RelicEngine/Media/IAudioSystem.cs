using RelicEngine.Resources;

namespace RelicEngine.Media;

public interface IAudioSystem
{
    Resource? Waves { get; }
    Resource? GetWaves(int peerId) => null;
    float Volume { get; set; }

    bool Initialize(int sampleRate);
}
