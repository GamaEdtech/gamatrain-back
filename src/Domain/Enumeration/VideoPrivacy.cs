namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>Who can watch a video on its host (YouTube's <c>privacyStatus</c>). Only <c>Public</c> and <c>Unlisted</c>
    /// videos can be embedded on the website.</summary>
    public sealed class VideoPrivacy : Enumeration<VideoPrivacy, byte>
    {
        [Display]
        public static readonly VideoPrivacy Public = new(nameof(Public), 0);

        [Display]
        public static readonly VideoPrivacy Unlisted = new(nameof(Unlisted), 1);

        [Display]
        public static readonly VideoPrivacy Private = new(nameof(Private), 2);

        public VideoPrivacy()
        {
        }

        public VideoPrivacy(string name, byte value) : base(name, value)
        {
        }
    }
}
