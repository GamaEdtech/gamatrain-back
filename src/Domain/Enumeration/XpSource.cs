namespace GamaEdtech.Domain.Enumeration
{
    /// <summary>Where XP came from. Not stored as such: the weekly row keeps the practice part apart, the rest is one total.</summary>
    public enum XpSource
    {
        /// <summary>Not set.</summary>
        None = 0,

        /// <summary>The practice game: answers, the daily goal, perfect rounds, fixed mistakes.</summary>
        Practice = 1,

        /// <summary>Online exams and quick tests.</summary>
        Exams = 2,

        /// <summary>Approved contributions: school reviews, photos, posts, comments, exam question reviews.</summary>
        Contributions = 3,

        /// <summary>Anything else that earns XP (the easter eggs).</summary>
        Other = 4,
    }
}
