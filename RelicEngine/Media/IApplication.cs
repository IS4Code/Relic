using System.Threading;

namespace RelicEngine.Media;

public interface IApplication
{
    int WaitTimeout => Timeout.Infinite;

    CancellationToken CancellationToken => CancellationToken.None;

    void DoEvents()
    {

    }
}
