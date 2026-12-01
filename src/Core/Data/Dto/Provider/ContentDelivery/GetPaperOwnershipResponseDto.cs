namespace GamaEdtech.Data.Dto.Provider.ContentDelivery
{
    /// <summary>Which of a past paper's files the caller already owns.</summary>
    public sealed class GetPaperOwnershipResponseDto
    {
        /// <summary>The ids of the files the caller owns (<c>PastPaperFiles.Id</c>).</summary>
        public IReadOnlyList<long> FileIds { get; set; } = [];
    }
}
