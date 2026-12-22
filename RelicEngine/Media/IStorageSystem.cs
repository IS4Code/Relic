using System.IO;

namespace RelicEngine.Media;

public interface IStorageSystem
{
    Stream? CreateSave();
    Stream? OpenSave();
}
