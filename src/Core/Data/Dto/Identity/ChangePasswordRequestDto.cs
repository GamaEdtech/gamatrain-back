namespace GamaEdtech.Data.Dto.Identity
{
    public sealed class ChangePasswordRequestDto
    {
        /// <summary>The code emailed by SendChangePasswordCodeAsync. When given, CurrentPassword is ignored.</summary>
        public string? Code { get; set; }

        public string? CurrentPassword { get; set; }

        public required string NewPassword { get; set; }
    }
}
