namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>Where a video is published; the provider key for IGenericFactory&lt;IVideoHostProvider, VideoHostType&gt;.</summary>
    public sealed class VideoHostType : Enumeration<VideoHostType, byte>
    {
        [Display]
        public static readonly VideoHostType YouTube = new(nameof(YouTube), 0);

        public VideoHostType()
        {
        }

        public VideoHostType(string name, byte value) : base(name, value)
        {
        }
    }
}
