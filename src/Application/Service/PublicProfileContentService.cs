namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;
    using System.Threading.Tasks;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Common.DataAccess.Specification.Impl;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Identity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Specification.Identity;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Builds the content sections of a public profile page. It depends on <see cref="IIdentityService"/> (for the visibility
    /// check) and on the content services; none of them may depend on this service, and <see cref="IIdentityService"/> must
    /// not depend on the content services: <c>Lazy&lt;T&gt;</c> is resolved eagerly here, so a cycle stops the app at startup.
    /// </summary>
    public sealed class PublicProfileContentService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<PublicProfileContentService>> localizer, Lazy<ILogger<PublicProfileContentService>> logger
        , Lazy<IIdentityService> identityService, Lazy<IPastPaperProfileContentService> pastPaperContentService
        , Lazy<IExamProfileContentService> examContentService, Lazy<IPostProfileContentService> postContentService)
        : LocalizableServiceBase<PublicProfileContentService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IPublicProfileContentService
    {
        /// <summary>The largest preview a caller can ask for, per content type; larger values are clamped, not rejected.</summary>
        public const int MaxLimit = 20;

        public async Task<ResultData<PublicProfileContentDto>> GetContentAsync([NotNull] PublicProfileContentRequestDto requestDto)
        {
            try
            {
                var profile = await identityService.Value.GetVisibleProfileAsync(requestDto.ProfileHandle, requestDto.UserId);
                if (profile.OperationResult is not OperationResult.Succeeded || profile.Data is null)
                {
                    return new(profile.OperationResult) { Errors = profile.Errors };
                }

                var ownerId = profile.Data.Id;
                var limit = ClampLimit(requestDto.Limit);

                // One after another on purpose: these services share request-scoped state (HttpContext, file service) that is
                // not thread-safe. Each read is an index seek on the owner column, and an empty type costs one COUNT only.
                var papers = await pastPaperContentService.Value.GetPublishedByOwnerAsync(ownerId, limit);
                if (papers.OperationResult is not OperationResult.Succeeded)
                {
                    return new(papers.OperationResult) { Errors = papers.Errors };
                }

                var exams = await examContentService.Value.GetPublishedByOwnerAsync(ownerId, limit);
                if (exams.OperationResult is not OperationResult.Succeeded)
                {
                    return new(exams.OperationResult) { Errors = exams.Errors };
                }

                var posts = await postContentService.Value.GetPublishedByOwnerAsync(ownerId, limit);
                if (posts.OperationResult is not OperationResult.Succeeded)
                {
                    return new(posts.OperationResult) { Errors = posts.Errors };
                }

                var paperCount = papers.Data.TotalRecordsCount ?? 0;
                var examCount = exams.Data.TotalRecordsCount ?? 0;
                var postCount = posts.Data.TotalRecordsCount ?? 0;

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        TotalRecordsCount = paperCount + examCount + postCount,
                        PastPaperCount = paperCount,
                        ExamCount = examCount,
                        PostCount = postCount,
                        PastPapers = papers.Data.List?.ToList() ?? [],
                        Exams = exams.Data.List?.ToList() ?? [],
                        Posts = posts.Data.List?.ToList() ?? [],
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PublicProfileRelatedTeachersDto>> GetRelatedTeachersAsync([NotNull] PublicProfileRelatedTeachersRequestDto requestDto)
        {
            try
            {
                var profile = await identityService.Value.GetVisibleProfileAsync(requestDto.ProfileHandle, requestDto.UserId);
                if (profile.OperationResult is not OperationResult.Succeeded || profile.Data is null)
                {
                    return new(profile.OperationResult) { Errors = profile.Errors };
                }

                // A student's board is not public (students are often minors), so it must not be inferable from this list.
                if (!CanShowRelatedTeachers(profile.Data.IsTeacher, profile.Data.Board))
                {
                    return new(OperationResult.Succeeded) { Data = new() };
                }

                var specification = new TeacherDirectorySpecification()
                    .And(new BoardEqualsSpecification(profile.Data.Board!.Value))
                    .AndNot(new IdEqualsSpecification<ApplicationUser, long>(profile.Data.Id));
                var related = await identityService.Value.GetProfilesListAsync(new()
                {
                    Specification = specification,
                    PagingDto = new()
                    {
                        PageFilter = new()
                        {
                            Skip = 0,
                            Size = ClampLimit(requestDto.Limit),
                            ReturnTotalRecordsCount = true,
                        },
                    },
                });
                return related.OperationResult is not OperationResult.Succeeded
                    ? new(related.OperationResult) { Errors = related.Errors }
                    : new(OperationResult.Succeeded)
                    {
                        Data = new()
                        {
                            TotalRecordsCount = related.Data.TotalRecordsCount ?? 0,
                            Teachers = related.Data.List?.ToList() ?? [],
                        },
                    };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        internal static int ClampLimit(int limit) => Math.Clamp(limit, 1, MaxLimit);

        internal static bool CanShowRelatedTeachers(bool isTeacher, int? board) => isTeacher && board > 0;
    }
}
