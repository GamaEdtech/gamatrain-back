namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>
    /// A tutorial video's way to YouTube (docs/business/tutorials.md, "Videos"): the bot uploads it (<c>Pending</c>), an admin
    /// approves it (<c>Approved</c>, waiting for the upload job) or rejects it; the job uploads it (<c>Uploading</c>) and it
    /// ends <c>Published</c> or <c>Failed</c>.
    /// </summary>
    public sealed class TutorialVideoStatus : Enumeration<TutorialVideoStatus, byte>
    {
        [Display]
        public static readonly TutorialVideoStatus Pending = new(nameof(Pending), 0);

        [Display]
        public static readonly TutorialVideoStatus Approved = new(nameof(Approved), 1);

        [Display]
        public static readonly TutorialVideoStatus Uploading = new(nameof(Uploading), 2);

        [Display]
        public static readonly TutorialVideoStatus Published = new(nameof(Published), 3);

        [Display]
        public static readonly TutorialVideoStatus Rejected = new(nameof(Rejected), 4);

        [Display]
        public static readonly TutorialVideoStatus Failed = new(nameof(Failed), 5);

        public TutorialVideoStatus()
        {
        }

        public TutorialVideoStatus(string name, byte value) : base(name, value)
        {
        }
    }
}
