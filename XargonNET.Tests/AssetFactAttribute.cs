using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

/// <summary>A [Fact] that is reported as skipped (not silently passed) when the game assets are absent.</summary>
public sealed class AssetFactAttribute : FactAttribute
{
    public AssetFactAttribute()
    {
        try { AssetSet.FindAssetsDir(); }
        catch (DirectoryNotFoundException) { Skip = "game assets not found"; }
    }
}

/// <summary>Skipped unless the assets include song 1 of episode 1.</summary>
public sealed class SongFactAttribute : FactAttribute
{
    public SongFactAttribute()
    {
        try
        {
            if (SongLibrary.FindPath(AssetSet.FindAssetsDir(), "1", 1) is null) Skip = "song files not found";
        }
        catch (DirectoryNotFoundException) { Skip = "game assets not found"; }
    }
}
