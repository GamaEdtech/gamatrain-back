namespace GamaEdtech.Data.Dto.Identity
{
    /// <summary>A profile the viewer is allowed to see (public, their own, or connections-only with a confirmed connection).</summary>
    public sealed class VisibleProfileDto
    {
        public long Id { get; set; }

        public int? Board { get; set; }

        public bool IsTeacher { get; set; }
    }
}
