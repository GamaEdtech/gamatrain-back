namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Linq;
    using System.Text.Json.Nodes;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.ExamImport;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.WebUtilities;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// The website's lookup lists (gama-api's <c>types/list</c>), read from the curriculum by each row's old id
    /// (<c>LegacyId</c>), which is still what content and the website use: boards, grades (qualifications), subjects
    /// (syllabuses, "Name (Code)"), topics (in tree order, a unit then its chapters), classifications (a board's papers and
    /// the resource types it offers), exam types, extra file types (document types) and variants. Courses are gone (no
    /// content used them), so their list is empty. gama-api's required parents are kept: without them a list is an error.
    /// </summary>
    public sealed class NativeTaxonomySource(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<NativeTaxonomySource>> logger)
        : ServiceBase<NativeTaxonomySource>(unitOfWorkProvider, httpContextAccessor, logger), ITaxonomySource
    {
        // The MCP import's option kinds, as gama-api's list and the request field that is its parent .
        private static readonly Dictionary<string, (string List, Func<ExamImportOptionsRequestDto, TaxonomyListRequestDto> Request)> ExamOptions = new(StringComparer.Ordinal)
        {
            ["board"] = ("section", _ => new() { Type = "section" }),
            ["grade"] = ("base", t => new() { Type = "base", SectionId = t.ParentId }),
            ["course"] = ("course", t => new() { Type = "course", SectionId = t.ParentId }),
            ["subject"] = ("lesson", t => new() { Type = "lesson", BaseId = t.ParentId, CourseId = t.CourseId }),
            ["topic"] = ("topic", t => new() { Type = "topic", LessonId = t.ParentId }),
            ["paper"] = ("exam_type", _ => new() { Type = "exam_type" }),
            ["classification"] = ("test_type", t => new() { Type = "test_type", SectionId = t.ParentId }),
        };

        // gama-api's school boards (Apb_loader_lib::get_sections, is_school).
        private static readonly int[] SchoolBoards = [1, 2, 67, 1178, 5111, 70];

        public async Task<ResultData<IEnumerable<ExamImportOptionDto>>> GetExamOptionsAsync([NotNull] ExamImportOptionsRequestDto requestDto)
        {
            if (!ExamOptions.TryGetValue(requestDto.Kind, out var option))
            {
                return new(OperationResult.NotValid) { Errors = [new() { Message = $"Unknown kind {requestDto.Kind}." }] };
            }

            var items = await GetTypeItemsAsync(option.Request(requestDto));
            return items.OperationResult is OperationResult.Succeeded
                ? new(OperationResult.Succeeded) { Data = [.. items.Data!.Select(t => new ExamImportOptionDto { Id = t.Id, Title = t.Title?.Trim() })] }
                : new(items.OperationResult) { Errors = items.Errors };
        }

        public async Task<ResultData<IReadOnlyList<TaxonomyItemDto>>> GetTypeItemsAsync([NotNull] TaxonomyListRequestDto requestDto)
        {
            try
            {
                if (!LegacyTaxonomyKinds.ByListName.TryGetValue(requestDto.Type, out var kind))
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = $"Unknown list {requestDto.Type}." }] };
                }

                // gama-api's own required parents: without them it answers an error, not an empty list.
                var parentKey = ParentKey(requestDto, kind, out var missing);
                if (missing is not null)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = $"The field {missing} is required." }] };
                }

                var rows = await RowsAsync(UnitOfWorkProvider.Value.CreateUnitOfWork(), kind, parentKey);
                return new(OperationResult.Succeeded)
                {
                    Data = [.. rows.Select(t => new TaxonomyItemDto
                    {
                        Id = t.Id,
                        Kind = t.Kind,
                        Title = t.Title,
                        ListOrder = t.ListOrder,
                        Parent = t.Parent,
                        IsSeason = t.Kind == LegacyTaxonomyKinds.Topic ? t.IsUnit : null,
                        IsPaper = t.IsPaper,
                    })],
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<JsonArray>> GetTypeListAsync([NotNull] string query)
        {
            try
            {
                var search = QueryHelpers.ParseQuery(query.StartsWith('?') ? query : "?" + query)
                    .ToDictionary(t => t.Key, t => t.Value.ToString(), StringComparer.Ordinal);
                long? Id(string key) => long.TryParse(search.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

                var type = search.GetValueOrDefault("type") ?? string.Empty;
                if (!LegacyTaxonomyKinds.ByListName.TryGetValue(type, out var kind))
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = $"Unknown list {type}." }] };
                }

                // A classification list asked with is_paper (gama-api's get_testType) keeps the board's papers or the rest. A
                // board list asked with is_school keeps the school boards or the rest.
                var isPaper = search.TryGetValue("is_paper", out var paperFlag) && kind == LegacyTaxonomyKinds.Classification ? Truthy(paperFlag) : (bool?)null;
                var isSchool = search.TryGetValue("is_school", out var schoolFlag) && kind == LegacyTaxonomyKinds.Board ? Truthy(schoolFlag) : (bool?)null;

                var request = new TaxonomyListRequestDto { Type = type, SectionId = Id("section_id"), BaseId = Id("base_id"), CourseId = Id("course_id"), LessonId = Id("lesson_id") };
                var parentKey = ParentKey(request, kind, out var missing);
                if (missing is not null)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = $"The field {missing} is required." }] };
                }

                IEnumerable<ListRow> rows = await RowsAsync(UnitOfWorkProvider.Value.CreateUnitOfWork(), kind, parentKey);
                if (isPaper is bool paper)
                {
                    rows = rows.Where(t => t.IsPaper == paper);
                }

                if (isSchool is bool school)
                {
                    rows = rows.Where(t => SchoolBoards.Contains(t.Id) == school);
                }

                return new(OperationResult.Succeeded) { Data = [.. rows.Select(t => (JsonNode)ListItem(t, isPaper is not null || isSchool is not null))] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>One item of a list: its old id, which is what content and the website use, and gama-api's fields.</summary>
        internal sealed record ListRow(int Id, short Kind, string Title, int ListOrder, string Parent, bool IsUnit = false, bool? IsPaper = null);

        /// <summary>
        /// The items of one list under one parent key (as <see cref="ParentKey"/> gives it; null for the whole list), in the
        /// list's order. Only curriculum rows with an old id are listed: the website and content know no other.
        /// </summary>
        internal static async Task<List<ListRow>> RowsAsync(IUnitOfWork uow, short kind, string? parentKey)
        {
            var parent = int.TryParse(parentKey, NumberStyles.None, CultureInfo.InvariantCulture, out var key) ? key : (int?)null;
            switch (kind)
            {
                case LegacyTaxonomyKinds.Board:
                    return [.. (await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null)
                        .Select(t => new { Id = t.LegacyId!.Value, t.Name, t.ListOrder }).ToListAsync())
                        .OrderBy(t => t.ListOrder).ThenBy(t => t.Id)
                        .Select(t => new ListRow(t.Id, kind, t.Name ?? string.Empty, t.ListOrder, string.Empty))];

                case LegacyTaxonomyKinds.Grade:
                {
                    var grades = from q in uow.GetRepository<CurriculumQualification, int>().GetManyQueryable(t => t.LegacyId != null)
                                 join b in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null) on q.BoardId equals b.Id
                                 select new { Id = q.LegacyId!.Value, q.Name, q.ListOrder, Board = b.LegacyId!.Value };
                    grades = parentKey is null ? grades : grades.Where(t => t.Board == parent);
                    return [.. (await grades.ToListAsync()).OrderBy(t => t.ListOrder).ThenBy(t => t.Id)
                        .Select(t => new ListRow(t.Id, kind, t.Name ?? string.Empty, t.ListOrder, Invariant(t.Board)))];
                }

                case LegacyTaxonomyKinds.Subject:
                {
                    // The key is "course,grade"; there are no courses any more, so only course 0 has subjects.
                    var parts = parentKey?.Split(',') ?? [];
                    if (parentKey is not null && (parts.Length != 2 || parts[0] != "0" || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out key)))
                    {
                        return [];
                    }

                    var subjects = from s in uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => t.LegacyId != null)
                                   join q in uow.GetRepository<CurriculumQualification, int>().GetManyQueryable(t => t.LegacyId != null) on s.QualificationId equals q.Id
                                   select new { Id = s.LegacyId!.Value, s.Name, s.Code, s.ListOrder, Grade = q.LegacyId!.Value };
                    subjects = parentKey is null ? subjects : subjects.Where(t => t.Grade == key);
                    return [.. (await subjects.ToListAsync()).OrderBy(t => t.ListOrder).ThenBy(t => t.Id)
                        .Select(t => new ListRow(t.Id, kind, CurriculumLookup.SubjectTitle(t.Name, t.Code) ?? string.Empty, t.ListOrder, "0," + Invariant(t.Grade)))];
                }

                case LegacyTaxonomyKinds.Topic:
                {
                    var topics = from t in uow.GetRepository<CurriculumTopic, int>().GetManyQueryable(t => t.LegacyId != null)
                                 join s in uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => t.LegacyId != null) on t.SyllabusId equals s.Id
                                 select new { t.Id, LegacyId = t.LegacyId!.Value, t.ParentTopicId, t.Name, t.IsUnit, t.ListOrder, Subject = s.LegacyId!.Value };
                    topics = parentKey is null ? topics : topics.Where(t => t.Subject == parent);
                    var all = await topics.ToListAsync();

                    // gama-api's flat list: a unit, then its chapters, each by list order; numbered again in that order.
                    List<ListRow> rows = [];
                    foreach (var subject in all.GroupBy(t => t.Subject).OrderBy(t => t.Key))
                    {
                        foreach (var unit in subject.Where(t => t.ParentTopicId is null).OrderBy(t => t.ListOrder).ThenBy(t => t.Id))
                        {
                            foreach (var topic in subject.Where(t => t.ParentTopicId == unit.Id).OrderBy(t => t.ListOrder).ThenBy(t => t.Id).Prepend(unit))
                            {
                                rows.Add(new(topic.LegacyId, kind, (topic.Name ?? string.Empty).Replace("**", string.Empty, StringComparison.Ordinal).Trim(), rows.Count + 1,
                                    Invariant(topic.Subject), topic.ParentTopicId is null && topic.IsUnit));
                            }
                        }
                    }

                    return rows;
                }

                case LegacyTaxonomyKinds.Classification:
                {
                    // A board's papers (shared by its subjects) first, then the resource types it offers.
                    var papers = await (from p in uow.GetRepository<CurriculumPaper, int>().GetManyQueryable(t => t.LegacyId != null)
                                        join s in uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable() on p.SyllabusId equals s.Id
                                        join q in uow.GetRepository<CurriculumQualification, int>().GetManyQueryable() on s.QualificationId equals q.Id
                                        join b in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null) on q.BoardId equals b.Id
                                        where parentKey == null || b.LegacyId == parent
                                        select new { p.Id, LegacyId = p.LegacyId!.Value, p.Name, p.ListOrder, Board = b.LegacyId!.Value }).ToListAsync();
                    var resources = await (from r in uow.GetRepository<CurriculumResourceType, int>().GetManyQueryable(t => t.LegacyId != null)
                                           join l in uow.GetRepository<CurriculumBoardResourceType, int>().GetManyQueryable() on r.Id equals l.ResourceTypeId
                                           join b in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null) on l.BoardId equals b.Id
                                           select new { LegacyId = r.LegacyId!.Value, r.Name, r.ListOrder, Board = b.LegacyId!.Value }).ToListAsync();
                    var offered = resources.Where(t => parentKey is null || t.Board == parent).Select(t => t.LegacyId).ToHashSet();
                    static string Boards(IEnumerable<int> boards) => string.Join('+', boards.Distinct().Order().Select(Invariant));
                    return
                    [
                        .. papers.GroupBy(t => t.LegacyId)
                            .Select(t => new ListRow(t.Key, kind, t.OrderBy(p => p.Id).First().Name ?? string.Empty, t.Min(p => p.ListOrder), Boards(t.Select(p => p.Board)), IsPaper: true))
                            .OrderBy(t => t.ListOrder).ThenBy(t => t.Id),
                        .. resources.Where(t => offered.Contains(t.LegacyId)).GroupBy(t => t.LegacyId)
                            .Select(t => new ListRow(t.Key, kind, t.First().Name ?? string.Empty, t.First().ListOrder, Boards(t.Select(p => p.Board)), IsPaper: false))
                            .OrderBy(t => t.ListOrder).ThenBy(t => t.Id),
                    ];
                }

                case LegacyTaxonomyKinds.Paper:
                    return [.. (await uow.GetRepository<CurriculumExamType, int>().GetManyQueryable(t => t.LegacyId != null).Select(t => new { Id = t.LegacyId!.Value, t.Name, t.ListOrder }).ToListAsync())
                        .OrderBy(t => t.ListOrder).ThenBy(t => t.Id).Select(t => new ListRow(t.Id, kind, t.Name ?? string.Empty, t.ListOrder, string.Empty))];

                case LegacyTaxonomyKinds.ExtraFileType:
                    return [.. (await uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable(t => t.LegacyId != null).Select(t => new { Id = t.LegacyId!.Value, t.Name, t.ListOrder }).ToListAsync())
                        .OrderBy(t => t.ListOrder).ThenBy(t => t.Id).Select(t => new ListRow(t.Id, kind, t.Name ?? string.Empty, t.ListOrder, string.Empty))];

                case LegacyTaxonomyKinds.Variant:
                    // One option per value, though each board's variant kind has its own row of it.
                    return [.. (await uow.GetRepository<CurriculumVariantOption, int>().GetManyQueryable(t => t.LegacyId != null)
                        .Select(t => new { t.Id, LegacyId = t.LegacyId!.Value, Title = t.Code ?? t.Label, t.ListOrder }).ToListAsync())
                        .GroupBy(t => t.LegacyId)
                        .Select(t => new ListRow(t.Key, kind, t.OrderBy(o => o.Id).First().Title ?? string.Empty, t.Min(o => o.ListOrder), string.Empty))
                        .OrderBy(t => t.ListOrder).ThenBy(t => t.Id)];

                default:
                    return [];
            }
        }

        /// <summary>An item as gama-api's <c>types/list</c> sends it: its columns as text, plus a subject's other columns, a
        /// topic's <c>season</c> and a classification's <c>is_paper</c>. A filtered board or classification list
        /// (<paramref name="plain"/>) sends the first five columns only.</summary>
        internal static JsonObject ListItem(ListRow item, bool plain = false)
        {
            JsonObject data = new()
            {
                ["id"] = Invariant(item.Id),
                ["master_"] = item.Kind.ToString(CultureInfo.InvariantCulture),
                ["list_order"] = Invariant(item.ListOrder),
                ["title"] = item.Title,
                ["parent"] = item.Parent,
            };
            if (plain)
            {
                return data;
            }

            switch (item.Kind)
            {
                case LegacyTaxonomyKinds.Subject:
                    data["parent2"] = "0";
                    data["test_link"] = null;
                    data["book_link"] = null;
                    data["metadata"] = string.Empty;
                    data["bit_delete"] = "0";
                    break;
                case LegacyTaxonomyKinds.Topic:
                    data["season"] = item.IsUnit;
                    break;
                case LegacyTaxonomyKinds.Classification:
                    data["is_paper"] = item.IsPaper is true;
                    break;
                default:
                    break;
            }

            return data;
        }

        private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

        // PHP's truthiness of a query value.
        private static bool Truthy(string? value) => value is { Length: > 0 } and not "0";

        /// <summary>The parent key a list is filtered by, or null for the whole list. gama-api ignores a parent of 0.</summary>
        internal static string? ParentKey(TaxonomyListRequestDto requestDto, short kind, out string? missingField)
        {
            missingField = null;
            static string? Key(long? id) => id is > 0 ? id.Value.ToString(CultureInfo.InvariantCulture) : null;
            switch (kind)
            {
                case LegacyTaxonomyKinds.Grade or LegacyTaxonomyKinds.Course:
                    missingField = Key(requestDto.SectionId) is null ? "section_id" : null;
                    return Key(requestDto.SectionId);
                case LegacyTaxonomyKinds.Subject:
                    missingField = Key(requestDto.BaseId) is null ? "base_id" : null;
                    return missingField is null ? $"{Key(requestDto.CourseId) ?? "0"},{Key(requestDto.BaseId)}" : null;
                case LegacyTaxonomyKinds.Topic:
                    missingField = Key(requestDto.LessonId) is null ? "lesson_id" : null;
                    return Key(requestDto.LessonId);
                case LegacyTaxonomyKinds.Classification:
                    return Key(requestDto.SectionId);
                default:
                    return null;
            }
        }
    }
}
