using System.Diagnostics.CodeAnalysis;
using RelicEngine.Resources;

namespace RelicEngine.Media;

public interface IGraphicsSystem
{
    Resource? Screen { get; }
    Resource? GetScreen(int peerId) => null;

    [MemberNotNullWhen(true, nameof(Screen))]
    bool Initialize(int fps, int width, int height, int aspectX, int aspectY);

    bool Present();
}
