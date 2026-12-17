namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Post;
    using GamaEdtech.Domain.Entity;

    [Injectable]
    public interface IPostService
    {
        /// <param name="requestDto">Filter (specification) and paging; its SortFilter, when given, decides the order.</param>
        /// <param name="latestUpdateFirst">
        /// The public list's order when the request asks for none: by last update, the later of the publish date and the
        /// last change (an edit, confirm/reject or feature; the creation date for a post never changed), newest first.
        /// </param>
        /// <param name="podcastRequestsFirst">
        /// The podcast bot's order (admin list with hasPodcast=false) when the request asks for none: posts whose podcast an
        /// edit dropped (<c>PodcastRequestDate</c>) first, oldest request first, then newest first.
        /// </param>
        Task<ResultData<ListDataSource<PostsDto>>> GetPostsAsync(ListRequestDto<Post>? requestDto = null, bool latestUpdateFirst = false, bool podcastRequestsFirst = false);
        Task<ResultData<IReadOnlyList<KeyValuePair<long, string?>>>> GetPostsTitleAsync([NotNull] ISpecification<Post> specification);
        Task<ResultData<PostDto>> GetPostAsync([NotNull] ISpecification<Post> specification);
        Task<ResultData<PostEditDto>> GetPostForEditAsync([NotNull] ISpecification<Post> specification);
        Task<ResultData<long>> ManagePostAsync([NotNull] ManagePostRequestDto requestDto);
        Task<ResultData<bool>> RemovePostAsync([NotNull] ISpecification<Post> specification);
        Task<ResultData<bool>> LikePostAsync([NotNull] PostReactionRequestDto requestDto);
        Task<ResultData<bool>> DislikePostAsync([NotNull] PostReactionRequestDto requestDto);
        Task<ResultData<bool>> PostExistsAsync([NotNull] ISpecification<Post> specification);
        Task<ResultData<bool>> ConfirmPostAsync(long postId, bool notifyUser);
        Task<ResultData<bool>> RejectPostAsync(long postId, string? comment, long userId);
        Task<ResultData<bool>> SetPostFeaturedAsync(long postId, bool isFeatured, long userId);
        Task<ResultData<bool>> IsCreatorOfPostAsync(long postId, long userId);
        /// <summary>
        /// Counts a person's view of a published post's page and answers the post's view count (null when there's no such
        /// published post). <paramref name="visitorKey"/> (the visitor's hashed IP) counts once per post an hour; null counts nothing.
        /// </summary>
        Task<ResultData<long?>> RecordPostViewAsync(long id, string? visitorKey);

        #region Comments

        Task<ResultData<ListDataSource<PostCommentDto>>> GetPostCommentsAsync(ListRequestDto<PostComment>? requestDto = null);
        Task<ResultData<bool>> LikePostCommentAsync([NotNull] PostCommentReactionRequestDto requestDto);
        Task<ResultData<bool>> DislikePostCommentAsync([NotNull] PostCommentReactionRequestDto requestDto);
        Task<ResultData<long>> CreatePostCommentAsync([NotNull] CreatePostCommentRequestDto requestDto);
        Task<ResultData<bool>> ConfirmPostCommentAsync(long commentId, bool notifyUser);
        Task<ResultData<bool>> RejectPostCommentAsync(long commentId, string? comment, long userId);
        Task<ResultData<bool>> CommentExistsAsync([NotNull] ISpecification<PostComment> specification);

        #endregion

        #region Job

        Task<ResultData<bool>> UpdatePostReactionsAsync(long? postId = null);
        Task<ResultData<bool>> UpdatePostCommentReactionsAsync(long? postCommentId = null);
        Task<ResultData<int>> NormalizePostSlugsAsync();

        #endregion
    }
}
