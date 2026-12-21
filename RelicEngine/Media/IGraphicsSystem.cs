using System.Diagnostics.CodeAnalysis;
using RelicEngine.Resources;

namespace RelicEngine.Media;

public interface IGraphicsSystem
{
    Resource? Screen { get; }
    Resource? GetScreen(int peerId) => peerId == 0 ? Screen : null;

    [MemberNotNullWhen(true, nameof(Screen))]
    bool Initialize(int width, int height);

    bool Present();
}
