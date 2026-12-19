using RelicEngine.Resources;

namespace RelicEngine.Media;

public interface IAudioSystem
{
    Resource? Waves { get; }
    float Volume { get; set; }
}
