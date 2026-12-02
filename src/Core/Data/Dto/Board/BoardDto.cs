namespace GamaEdtech.Data.Dto.Board
{
    public sealed class BoardDto
    {
        public int Id { get; set; }
        public int? Code { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Icon { get; set; }

        /// <summary>A school's board: whether it is shown to visitors (a hidden board has no search filter or content yet).</summary>
        public bool IsEnabled { get; set; }
    }
}
