#pragma warning disable IDE0130

using Robust.Shared.Utility;

namespace Content.Shared.Entry;

public sealed partial class EntryPoint
{
    private readonly ResPath _cityPartialDirectory = new("/Prototypes/_City/Partials/");

    private void RegisterCityPartials()
    {
        _prototypeManager.PartialDirectory(_cityPartialDirectory, 0);
    }
}
