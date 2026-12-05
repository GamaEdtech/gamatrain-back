namespace GamaEdtech.Presentation.ViewModel.Bookmark
{
    /// <summary>The signed-in user's bookmarks, newest first.</summary>
    public sealed class BookmarkListRequestViewModel
    {
        /// <summary>Paper or Exam (the website's <c>papers</c>/<c>exams</c> work too); empty for both.</summary>
        public string? Type { get; set; }

        public int? Page { get; set; }

        /// <summary>1 to 100, 20 by default.</summary>
        public int? PageSize { get; set; }
    }

    public sealed class BookmarkStateViewModel
    {
        public bool Bookmarked { get; set; }
    }
}
