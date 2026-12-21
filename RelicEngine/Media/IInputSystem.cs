using RelicEngine.Resources;

namespace RelicEngine.Media;

public interface IInputSystem
{
    Resource? Keyboard { get; }
    Resource? GetKeyboard(int peerId) => peerId == 0 ? Keyboard : null;
}
