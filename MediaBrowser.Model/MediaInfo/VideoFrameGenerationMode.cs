namespace MediaBrowser.Model.MediaInfo;

/// <summary>
/// Frame interpolation model used during video transcoding.
/// </summary>
public enum VideoFrameGenerationMode
{
    /// <summary>
    /// Keep the source cadence.
    /// </summary>
    None = 0,

    /// <summary>
    /// Use Lossless Scaling Frame Generation 3.
    /// </summary>
    Lsfg3 = 1,

    /// <summary>
    /// Use Lossless Scaling Frame Generation 2.
    /// </summary>
    Lsfg2 = 2,

    /// <summary>
    /// Use Lossless Scaling Frame Generation 1.
    /// </summary>
    Lsfg1 = 3
}
