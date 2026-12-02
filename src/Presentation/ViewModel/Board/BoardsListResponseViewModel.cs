namespace GamaEdtech.Presentation.ViewModel.Board
{
    public sealed class BoardsListResponseViewModel
    {
        public int? Id { get; set; }
        public int? Code { get; set; }
        public string? Title { get; set; }
        public string? Icon { get; set; }

        /// <summary>Only on a school's boards: whether the board is shown to visitors, so the school page links it to its
        /// search page (a hidden board's would be empty); null elsewhere.</summary>
        public bool? IsEnabled { get; set; }
    }
}
