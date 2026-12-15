namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Linq;
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.WebUtilities;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Tutorials from this backend's copy (<c>Tutorials</c>, the types copy, our users), answering the website's calls as
    /// gama-api does: a tutorial's page, the lesson tree and the tutorials search. The author is <c>DisplayOwnerUserId</c>; the content's images are
    /// served from this backend's public storage and the HTML is sanitized. See docs/business/tutorials.md.
    /// </summary>
    public sealed partial class NativeTutorialSource(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<NativeTutorialSource>> logger, Lazy<IFileService> fileService)
        : ServiceBase<NativeTutorialSource>(unitOfWorkProvider, httpContextAccessor, logger), ITutorialSource
    {
        private const int DefaultPerPage = 10;
        private const int MaxPerPage = 50;
        private const int MaxPerPageMore = 1000;
        private const int TreeTutorialsPerTopic = 20;
        private const string PagePrefix = "درسنامه آموزشی";


        public async Task<ResultData<JsonObject>> GetTutorialAsync(long id)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var tutorial = await uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Id == id && t.Status == TutorialStatus.Confirmed).FirstOrDefaultAsync();
                if (tutorial is null)
                {
                    return NoResult<JsonObject>();
                }

                // gama-api counts a view each time a tutorial's page is fetched (here: once per cache refresh of the page).
                if (await CountViewAsync(uow, id))
                {
                    tutorial.ViewCount++;
                }

                var context = await LoadContextAsync(uow, [tutorial]);
                JsonObject data = new()
                {
                    ["id"] = Invariant(tutorial.Id),
                    ["section"] = Invariant(context.Place(tutorial).Board ?? 0),
                    ["base"] = Invariant(context.Place(tutorial).Grade ?? 0),
                    ["course"] = "0",
                    ["lesson"] = Invariant(context.Place(tutorial).Subject ?? 0),
                    ["topic"] = context.Place(tutorial).Topics ?? string.Empty,
                    ["title"] = tutorial.Title,
                    ["content"] = Content(tutorial.Content),
                    ["up_date"] = Written(tutorial.LastModifyDate),
                    ["views"] = Invariant(tutorial.ViewCount),
                    ["status"] = Invariant(tutorial.Status.Value),
                };
                AddTitles(data, tutorial, context);
                data["title_url"] = PastPaperOutput.TitleUrl(tutorial.Title);
                data["pageTitle"] = (tutorial.Title ?? string.Empty).Trim();
                data["pageDescription"] = PageDescription(tutorial.Title, tutorial.Description, (string?)data["lesson_title"], (string?)data["base_title"]);
                var videos = await VideosAsync(uow, id);
                data["video"] = videos.Count == 0 ? null : videos[0]!.DeepClone();
                data["videos"] = videos;
                return new(OperationResult.Succeeded) { Data = data };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<JsonObject>> GetLessonTreeAsync(long subjectId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var key = subjectId.ToString(CultureInfo.InvariantCulture);
                var subject = await uow.GetRepository<Domain.Entity.Curriculum.CurriculumSyllabus, int>().GetManyQueryable(t => t.LegacyId == subjectId)
                    .Select(t => new { t.Name, t.Code }).FirstOrDefaultAsync();
                if (subject is null)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "wrongLessonId", Reference = "wrongLessonId" }] };
                }

                // gama-api's seasonTree: the subject's topics in list order; a season (a unit) starts a group, the topics after
                // it are its chapters (a topic before any season stands alone).
                var topics = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.Topic, key);
                var tutorials = await TutorialsByTopicAsync(uow, topics.Select(t => (long)t.Id));

                JsonArray list = [];
                JsonObject? season = null;
                foreach (var topic in topics)
                {
                    JsonObject item = new() { ["id"] = topic.Id.ToString(CultureInfo.InvariantCulture), ["title"] = topic.Title, ["season"] = topic.IsUnit };
                    if ((bool)item["season"]!)
                    {
                        season = item;
                        season["chapters"] = new JsonArray();
                        season["tutorialsNum"] = 0;
                        list.Add(season);
                    }
                    else
                    {
                        item["tutorials"] = Tutorials(tutorials, topic.Id);
                        if (season is not null)
                        {
                            season["chapters"]!.AsArray().Add(item);
                            season["tutorialsNum"] = (int)season["tutorialsNum"]! + item["tutorials"]!.AsArray().Count;
                        }
                        else
                        {
                            list.Add(item);
                        }
                    }
                }

                // A season without chapters lists its own tutorials, as gama-api does.
                foreach (var node in list.OfType<JsonObject>().Where(t => (bool)t["season"]! && t["chapters"]!.AsArray().Count == 0))
                {
                    _ = node.Remove("chapters");
                    _ = node.Remove("tutorialsNum");
                    node["tutorials"] = Tutorials(tutorials, int.Parse((string)node["id"]!, CultureInfo.InvariantCulture));
                }

                return new(OperationResult.Succeeded) { Data = new() { ["id"] = key, ["title"] = CurriculumLookup.SubjectTitle(subject.Name, subject.Code), ["list"] = list } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        private const int RelatedTutorialCount = 3;

        /// <summary>
        /// gama-api's related tutorials (<c>Recommendation_lib::tutorials</c>) for a paper, exam or tutorial page: published
        /// tutorials of the item's grade and subject, newest update first, then of its grade only, until there are 3. Never the
        /// tutorial itself.
        /// </summary>
        public async Task<ResultData<JsonArray>> GetRelatedTutorialsAsync([NotNull] string source, long id)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                if (await RelatedContent.FindAsync(uow, source, id) is not { } item)
                {
                    return NoResult<JsonArray>();
                }

                var self = item.Own(RelatedContent.TutorialKind);
                List<long> picked = [];
                var subject = item.Syllabus;
                while (picked.Count < RelatedTutorialCount)
                {
                    var query = uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Status == TutorialStatus.Confirmed && t.Id != self && !picked.Contains(t.Id));
                    if (item.Level is int level)
                    {
                        query = query.Where(t => t.CurriculumQualificationId == level);
                    }

                    if (subject is int syllabus)
                    {
                        query = query.Where(t => t.CurriculumSyllabusId == syllabus);
                    }

                    picked.AddRange(await query.OrderByDescending(t => t.LastModifyDate).ThenByDescending(t => t.Id)
                        .Select(t => t.Id).Take(RelatedTutorialCount - picked.Count).ToListAsync());

                    // Not enough of the subject: the rest from the whole grade (gama-api's second round).
                    if (subject is null)
                    {
                        break;
                    }

                    subject = null;
                }

                return new(OperationResult.Succeeded) { Data = await RelatedRowsAsync(uow, picked) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>The published tutorials among <paramref name="ids"/>, in their order, as related rows (a school page's study
        /// resources). A tutorial unpublished since its id was picked is left out.</summary>
        public async Task<ResultData<JsonArray>> GetTutorialRowsAsync([NotNull] IReadOnlyList<long> ids)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                List<long> wanted = [.. ids];
                var published = await uow.GetRepository<Tutorial>()
                    .GetManyQueryable(t => wanted.Contains(t.Id) && t.Status == TutorialStatus.Confirmed)
                    .Select(t => t.Id).ToListAsync();
                return new(OperationResult.Succeeded) { Data = await RelatedRowsAsync(uow, [.. wanted.Where(published.Contains)]) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>These tutorials' search rows, in the order of <paramref name="picked"/>.</summary>
        private async Task<JsonArray> RelatedRowsAsync(IUnitOfWork uow, List<long> picked)
        {
            var tutorials = await uow.GetRepository<Tutorial>().GetManyQueryable(t => picked.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
            var context = await LoadContextAsync(uow, [.. tutorials.Values]);
            return [.. picked.Where(tutorials.ContainsKey).Select(t => (JsonNode)SearchItem(tutorials[t], context))];
        }

        public async Task<ResultData<JsonObject>> SearchTutorialsAsync([NotNull] string query)
        {
            try
            {
                var search = QueryHelpers.ParseQuery(query.StartsWith('?') ? query : "?" + query)
                    .ToDictionary(t => t.Key, t => (string?)t.Value.ToString(), StringComparer.Ordinal);
                var perPageLimit = search.ContainsKey("ineedmore") ? MaxPerPageMore : MaxPerPage;
                var perPage = Number(search, "perpage") is long p and > 0 ? (int)Math.Min(p, perPageLimit) : DefaultPerPage;
                var page = Number(search, "page") is long p2 and > 0 ? p2 : 1;

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var linked = await FilterAsync(uow, search);
                var tutorials = linked.Query;
                var total = await tutorials.CountAsync();
                var list = await Sorted(tutorials, search.GetValueOrDefault("sortby"), linked.Rank).Skip((int)((page - 1) * perPage)).Take(perPage).ToListAsync();
                var ranks = await linked.RanksAsync([.. list.Select(t => t.Id)]);
                var context = await LoadContextAsync(uow, list);

                JsonArray items = [];
                foreach (var tutorial in list)
                {
                    var item = SearchItem(tutorial, context);
                    if (linked.IsLinked)
                    {
                        item["link_source"] = CurriculumLinking.Linked<Tutorial>.Source(ranks.GetValueOrDefault(tutorial.Id));
                    }

                    items.Add(item);
                }

                return new(OperationResult.Succeeded) { Data = new() { ["num"] = total, ["list"] = items } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>Published tutorials matching gama-api's search filters: a topic (with its linked topics), else the
        /// subject, else the board, course and grade (each with the topics imported into it); and, as this backend adds, a
        /// title search (the title, description or keywords contain it).</summary>
        private static async Task<CurriculumLinking.Linked<Tutorial>> FilterAsync(IUnitOfWork uow, Dictionary<string, string?> search)
        {
            var query = uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Status == TutorialStatus.Confirmed);

            if (search.GetValueOrDefault("title") is { Length: > 0 } title)
            {
                var text = title.Trim();
                query = query.Where(t => t.Title!.Contains(text) || (t.Description != null && t.Description.Contains(text))
                    || (t.Keywords != null && t.Keywords.Contains(text)));
            }

            // The deepest place brings in its linked topics from the curriculum (one hop through GAMA, the board's tab scope,
            // ranked); a place the curriculum doesn't know is only itself. The request's old ids are translated to curriculum
            // rows here, and tutorials matched on their curriculum keys.
            var lessonId = Number(search, "lesson");
            var sectionId = Number(search, "section");
            var gradeId = Number(search, "base");
            var topicId = Number(search, "topic");
            var place = await CurriculumLinking.PlaceAsync(uow, sectionId, gradeId, lessonId, Number(search, "course"));
            System.Linq.Expressions.Expression<Func<Tutorial, bool>> ownPlace = place switch
            {
                { None: true } => t => false,
                { Syllabus: int syllabus } => t => t.CurriculumSyllabusId == syllabus,
                _ => t => (place.Board == null || t.CurriculumBoardId == place.Board) && (place.Level == null || t.CurriculumQualificationId == place.Level),
            };
            return await CurriculumLinking.LinkAsync(uow, query, CurriculumContentKind.Tutorial, CurriculumContentTab.Tutorials, place, topicId, ownPlace);
        }

        /// <summary>gama-api's tutorial order (<c>Tutorial_model::orders</c>): newest change first unless asked otherwise.</summary>
        // A linked list is ordered by its groups first (own, GAMA, the other boards), then as asked.
        private static IQueryable<Tutorial> Sorted(IQueryable<Tutorial> query, string? sortBy, System.Linq.Expressions.Expression<Func<Tutorial, int>>? rank = null) => sortBy switch
        {
            "idDesc" => CurriculumLinking.OrderFirst(query, rank, t => t.Id, true),
            "subdateDesc" or "subdatedesc" or "subdate" => CurriculumLinking.OrderFirst(query, rank, t => t.CreationDate, true).ThenByDescending(t => t.Id),
            "subdateAsc" => CurriculumLinking.OrderFirst(query, rank, t => t.CreationDate, false).ThenBy(t => t.Id),
            "view" or "viewsDesc" => CurriculumLinking.OrderFirst(query, rank, t => t.ViewCount, true).ThenByDescending(t => t.Id),
            "topic" or "topicAsc" => CurriculumLinking.OrderFirst(query, rank, t => t.TopicOrder, false).ThenBy(t => t.Id),
            _ => CurriculumLinking.OrderFirst(query, rank, t => t.LastModifyDate, true).ThenByDescending(t => t.Id),
        };

        /// <summary>Up to 20 published tutorials of each topic (gama-api's <c>getListByTopic</c>, newest change first).</summary>
        private static async Task<Dictionary<long, List<(long Id, string? Title)>>> TutorialsByTopicAsync(IUnitOfWork uow, IEnumerable<long> topicIds)
        {
            List<int?> legacy = [.. topicIds.Distinct().Select(t => (int?)t)];
            Dictionary<long, List<(long, string?)>> byTopic = [];
            if (legacy.Count == 0)
            {
                return byTopic;
            }

            // Through the tutorials' topic rows: each curriculum topic of these old ids, its published tutorials.
            var rows = await (from c in uow.GetRepository<Domain.Entity.Curriculum.CurriculumContentTopic>().GetManyQueryable(t => t.ContentKind == CurriculumContentKind.Tutorial)
                              join topic in uow.GetRepository<Domain.Entity.Curriculum.CurriculumTopic, int>().GetManyQueryable(t => legacy.Contains(t.LegacyId)) on c.TopicId equals topic.Id
                              join t in uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Status == TutorialStatus.Confirmed) on c.ContentId equals t.Id
                              orderby t.LastModifyDate descending, t.Id descending
                              select new { t.Id, t.Title, Topic = topic.LegacyId!.Value }).ToListAsync();
            foreach (var row in rows)
            {
                if (!byTopic.TryGetValue(row.Topic, out var list))
                {
                    byTopic[row.Topic] = list = [];
                }

                if (list.Count < TreeTutorialsPerTopic)
                {
                    list.Add((row.Id, row.Title));
                }
            }

            return byTopic;
        }

        private static JsonArray Tutorials(Dictionary<long, List<(long Id, string? Title)>> byTopic, long topicId) =>
            [.. (byTopic.GetValueOrDefault(topicId) ?? []).Select(t => (JsonNode)new JsonObject
            {
                ["id"] = t.Id.ToString(CultureInfo.InvariantCulture),
                ["title"] = t.Title,
                ["title_url"] = PastPaperOutput.TitleUrl(t.Title),
            })];

        /// <summary>A tutorial in the search list (gama-api's search item).</summary>
        private JsonObject SearchItem(Tutorial tutorial, Context context)
        {
            var owner = tutorial.DisplayOwnerUserId is long ownerId ? context.Owners.GetValueOrDefault(ownerId) : null;
            JsonObject data = new()
            {
                ["id"] = Invariant(tutorial.Id),
                ["user_id"] = Invariant(tutorial.DisplayOwnerUserId),
                ["section"] = Invariant(context.Place(tutorial).Board ?? 0),
                ["base"] = Invariant(context.Place(tutorial).Grade ?? 0),
                ["course"] = "0",
                ["lesson"] = Invariant(context.Place(tutorial).Subject ?? 0),
                ["topic"] = context.Place(tutorial).Topics ?? string.Empty,
                ["title"] = tutorial.Title,
                ["description"] = PastPaperOutput.Escaped(tutorial.Description),
                ["status"] = Invariant(tutorial.Status.Value),
                ["views"] = Invariant(tutorial.ViewCount),
                ["subdate"] = PastPaperOutput.Written(tutorial.CreationDate),
                ["up_date"] = Written(tutorial.LastModifyDate),
                ["first_name"] = owner?.FirstName,
                ["last_name"] = owner?.LastName,
                // Our user's avatar; none means null, and the website shows its own default picture.
                ["avatar"] = fileService.Value.GetStaticFileUrl(new() { FileId = owner?.AvatarId, ContainerType = ContainerType.User }),
            };
            AddTitles(data, tutorial, context);
            // The image the result's card shows: a tutorial's subject picture. See docs/api/endpoints.md, SearchController.
            data["cover_pic"] = (string?)data["lesson_pic"];
            data["title_url"] = PastPaperOutput.TitleUrl(tutorial.Title);
            return data;
        }

        /// <summary>The board, grade, course and subject titles, the subject's picture and the decoded topics, as gama-api
        /// adds them to a tutorial (a missing type id adds nothing).</summary>
        private void AddTitles(JsonObject data, Tutorial tutorial, Context context)
        {
            string? Title(int? id) => id is > 0 && context.Items.TryGetValue(id.Value, out var item) ? item.Title : null;
            var place = context.Place(tutorial);
            Put(data, "section_title", Title(place.Board));
            Put(data, "base_title", Title(place.Grade));
            Put(data, "course_title", null);
            if (place.Subject is int subjectId)
            {
                data["lesson_title"] = Title(subjectId);
                data["lesson_pic"] = context.Items.TryGetValue(subjectId, out var subject) && !string.IsNullOrWhiteSpace(subject.Picture)
                    ? fileService.Value.GetStaticFileUrl(new() { FileId = subject.Picture, ContainerType = ContainerType.SubjectPicture })
                    : null;
            }

            if (!string.IsNullOrEmpty(place.Topics))
            {
                data["topic_info"] = TopicInfo(place.Topics, context);
            }
        }

        /// <summary>gama-api's <c>topicsDecoder</c>: each topic's id, order, title (season marks removed) and page range (always
        /// empty: the curriculum keeps none, and no topic had one).</summary>
        internal static JsonArray TopicInfo(string topicIds, Context context)
        {
            List<(int Order, JsonObject Node)> topics = [];
            foreach (var part in topicIds.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !context.Items.TryGetValue(id, out var item))
                {
                    continue;
                }

                var title = item.Title ?? string.Empty;
                // A unit is what the curriculum says it is (IsUnit, the one source of truth; gama-api used a "**" title mark
                // or a metadata test, which missed some units); a leftover "**" mark is taken off the title.
                var season = item.IsUnit;
                title = title.Replace("**", string.Empty, StringComparison.Ordinal).Trim();

                topics.Add((item.ListOrder, new JsonObject
                {
                    ["id"] = part,
                    ["order"] = item.ListOrder.ToString(CultureInfo.InvariantCulture),
                    ["title"] = title,
                    ["season"] = season,
                    ["pages"] = new JsonObject { ["from"] = null, ["to"] = null },
                }));
            }

            return [.. topics.OrderBy(t => t.Order).Select(t => (JsonNode)t.Node)];
        }

        /// <summary>gama-api's <c>pageMeta</c> description: "درسنامه آموزشی {topic} {book} شامل {headings} در گاما", the book and
        /// topic from a "book | topic" title (or the subject and grade), the headings from the "|"-separated description.</summary>
        internal static string PageDescription(string? title, string? description, string? subjectTitle, string? gradeTitle)
        {
            var parts = (title ?? string.Empty).Split('|', 2).Select(t => t.Trim()).ToArray();
            var book = parts[0];
            var topic = parts.Length > 1 ? parts[1] : string.Empty;
            if (topic.Length == 0)
            {
                topic = book;
                book = $"{LessonNumberRegex().Replace(subjectTitle ?? string.Empty, string.Empty).Trim()} {gradeTitle}".Trim();
            }
            else
            {
                book = (book.StartsWith(PagePrefix, StringComparison.Ordinal) ? book[PagePrefix.Length..] : book).Trim();
            }

            List<string> headings = [];
            foreach (var heading in TagRegex().Replace(description ?? string.Empty, string.Empty).Split('|'))
            {
                var text = LeadingNonWordRegex().Replace(SpacesRegex().Replace(heading, " "), string.Empty).Trim();
                if (text.Length > 0 && !headings.Contains(text, StringComparer.Ordinal))
                {
                    headings.Add(text);
                }
            }

            return $"{PagePrefix} {topic} {book}".Trim() + (headings.Count > 0 ? " شامل " + string.Join("، ", headings) : string.Empty) + " در گاما";
        }

        private string Content(string? content) => TutorialContent.ForPage(content, fileService.Value);

        internal sealed record Context(IReadOnlyDictionary<int, LookupItem> Items, IReadOnlyDictionary<long, OwnerInfo> Owners,
            IReadOnlyDictionary<long, CurriculumLegacyIds.Place>? Places = null)
        {
            /// <summary>The tutorial's place as the API prints it (old ids), from its curriculum keys.</summary>
            public CurriculumLegacyIds.Place Place(Tutorial tutorial) => Places?.GetValueOrDefault(tutorial.Id) ?? CurriculumLegacyIds.Place.None;
        }

        internal sealed record OwnerInfo(string? FirstName, string? LastName, string? AvatarId);

        private static async Task<Context> LoadContextAsync(IUnitOfWork uow, IReadOnlyCollection<Tutorial> tutorials)
        {
            var places = await CurriculumLegacyIds.TutorialsAsync(uow, tutorials);
            HashSet<int> ids = [];
            foreach (var place in places.Values)
            {
                ids.UnionWith(new int?[] { place.Board, place.Grade, place.Subject }.OfType<int>().Where(t => t > 0));
                ids.UnionWith((place.Topics ?? string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(t => t > 0));
            }

            List<int> itemIds = [.. ids];
            var items = await CurriculumLookup.LoadAsync(uow, itemIds);

            List<long> ownerIds = [.. tutorials.Select(t => t.DisplayOwnerUserId).OfType<long>().Distinct()];
            var owners = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => ownerIds.Contains(t.Id))
                .Select(t => new { t.Id, t.FirstName, t.LastName, t.AvatarId })
                .ToDictionaryAsync(t => t.Id, t => new OwnerInfo(t.FirstName, t.LastName, t.AvatarId));
            return new(items, owners, places);
        }

        /// <summary>Adds one view in one statement. Best effort: a failed count is logged and never fails the page.</summary>
        private async Task<bool> CountViewAsync(IUnitOfWork uow, long id)
        {
            try
            {
                _ = await uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Id == id)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.ViewCount, p => p.ViewCount + 1));
                return true;
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return false;
            }
        }

        /// <summary>The tutorial's videos on YouTube that can be embedded (public or unlisted), for the page's players and their
        /// <c>VideoObject</c> structured data: a series' published parts in part order (the latest video of each part), or
        /// else its latest single video; empty when there is none. <c>video</c> on the page is the first of them, kept for the
        /// website until it reads <c>videos</c>. See docs/business/tutorials.md, "Videos" and "Video series".</summary>
        private static async Task<JsonArray> VideosAsync(IUnitOfWork uow, long tutorialId)
        {
            var rows = await uow.GetRepository<TutorialVideo>()
                .GetManyQueryable(t => t.TutorialId == tutorialId && t.Status == TutorialVideoStatus.Published && t.Privacy != VideoPrivacy.Private && t.YouTubeVideoId != null)
                .OrderByDescending(t => t.PublishDate)
                .Select(t => new { t.YouTubeVideoId, t.Title, t.Description, t.DurationSeconds, t.PublishDate, t.PartNumber, t.PartCount, t.PartTitle, t.AfterHeading, t.SeriesPlaylistId })
                .ToListAsync();
            var parts = rows.Where(t => t.PartNumber is not null).GroupBy(t => t.PartNumber).Select(t => t.First()).OrderBy(t => t.PartNumber).ToList();
            var shown = parts.Count > 0 ? parts : [.. rows.Take(1)];
            return [.. shown.Select(video => (JsonNode)new JsonObject
            {
                ["youtubeId"] = video.YouTubeVideoId,
                ["title"] = video.Title,
                ["description"] = video.Description,
                ["duration"] = TutorialVideoService.IsoDuration(video.DurationSeconds),
                ["uploadDate"] = video.PublishDate?.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture),
                ["embedUrl"] = $"https://www.youtube.com/embed/{video.YouTubeVideoId}",
                ["thumbnailUrl"] = $"https://i.ytimg.com/vi/{video.YouTubeVideoId}/hqdefault.jpg",
                ["part"] = video.PartNumber,
                ["partCount"] = video.PartCount,
                ["partTitle"] = video.PartTitle,
                ["afterHeading"] = video.AfterHeading,
                ["playlistUrl"] = video.SeriesPlaylistId is null ? null : $"https://www.youtube.com/playlist?list={video.SeriesPlaylistId}",
            })];
        }

        private static ResultData<T> NoResult<T>() => new(OperationResult.Failed) { Errors = [new() { Message = "No result for this request." }] };

        private static string? Written(DateTimeOffset? date) => date is { } value ? PastPaperOutput.Written(value) : null;

        private static string? Invariant(long? value) => value?.ToString(CultureInfo.InvariantCulture);

        private static void Put(JsonObject data, string key, string? value)
        {
            if (value is not null)
            {
                data[key] = value;
            }
        }

        private static long? Number(Dictionary<string, string?> search, string key) =>
            search.TryGetValue(key, out var value) && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number != 0
                ? number
                : null;

        [System.Text.RegularExpressions.GeneratedRegex(@"\s*\(\d+\)")]
        private static partial System.Text.RegularExpressions.Regex LessonNumberRegex();

        [System.Text.RegularExpressions.GeneratedRegex("<[^>]*>")]
        private static partial System.Text.RegularExpressions.Regex TagRegex();

        [System.Text.RegularExpressions.GeneratedRegex(@"[\s ]+")]
        private static partial System.Text.RegularExpressions.Regex SpacesRegex();

        [System.Text.RegularExpressions.GeneratedRegex(@"^[^\p{L}\p{N}]+")]
        private static partial System.Text.RegularExpressions.Regex LeadingNonWordRegex();
    }
}
