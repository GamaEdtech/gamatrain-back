namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // The admin keeps the model consistent: one GAMA, links only through it, a row kept while something uses it, tab
    // scopes stored only when they differ from the default; and the read side answers from what was saved.
    public sealed class CurriculumAdminServiceTests : IDisposable
    {
        private const long AdminId = 7;
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public CurriculumAdminServiceTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["EnableAudit"] = bool.FalseString }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();
            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task ThereIsOneGamaAndLinksOnlyGoThroughIt()
        {
            var admin = Admin();
            var gama = (await admin.SaveBoardAsync(new() { Slug = "gama", Name = "GAMA", IsMaster = true }, AdminId)).Data;
            var cambridge = (await admin.SaveBoardAsync(new() { Slug = "cambridge", Name = "Cambridge" }, AdminId)).Data;
            var edexcel = (await admin.SaveBoardAsync(new() { Slug = "edexcel", Name = "Edexcel" }, AdminId)).Data;
            Assert.Equal(OperationResult.NotValid, (await admin.SaveBoardAsync(new() { Slug = "other", Name = "Other", IsMaster = true }, AdminId)).OperationResult);
            Assert.Equal(OperationResult.Duplicate, (await admin.SaveBoardAsync(new() { Slug = "gama", Name = "Again" }, AdminId)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await admin.SaveBoardAsync(new() { Slug = "Bad Slug", Name = "Bad" }, AdminId)).OperationResult);

            var g = await TopicAsync(admin, gama, "Differentiation");
            var c = await TopicAsync(admin, cambridge, "Differentiation");
            var e = await TopicAsync(admin, edexcel, "Differentiation");

            Assert.Equal(OperationResult.NotValid, (await admin.AddTopicLinkAsync(new() { MasterTopicId = c, TopicId = e })).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await admin.AddTopicLinkAsync(new() { MasterTopicId = c, TopicId = g })).OperationResult);
            Assert.Equal(OperationResult.Succeeded, (await admin.AddTopicLinkAsync(new() { MasterTopicId = g, TopicId = c })).OperationResult);
            Assert.Equal(OperationResult.Succeeded, (await admin.AddTopicLinkAsync(new() { MasterTopicId = g, TopicId = e })).OperationResult);
            Assert.Equal(OperationResult.Duplicate, (await admin.AddTopicLinkAsync(new() { MasterTopicId = g, TopicId = e })).OperationResult);

            // Cambridge's tutorials list: own, GAMA's, Edexcel's; its past papers too (since 2026-12-04 their default).
            var reader = Reader();
            var tutorials = (await reader.GetLinkedTopicsAsync(cambridge, c, CurriculumContentTab.Tutorials)).Data!;
            Assert.Equal([CurriculumLinkSource.Own, CurriculumLinkSource.Master, CurriculumLinkSource.OtherBoard], tutorials.Groups.Select(t => t.Source));
            Assert.Equal(e, tutorials.Groups[2].Topics.Single().Id);
            var papers = (await reader.GetLinkedTopicsAsync(cambridge, c, CurriculumContentTab.PastPapers)).Data!;
            Assert.Equal(CurriculumLinkScope.All, papers.Scope);
            Assert.Equal(tutorials.Groups.Select(t => t.Source), papers.Groups.Select(t => t.Source));
        }

        [Fact]
        public async Task ACopiedRowIsEditedHere()
        {
            _ = context.Set<CurriculumBoard>().Add(new() { Slug = "cambridge", Name = "Cambridge", LegacyId = 6627, CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            var id = context.Set<CurriculumBoard>().Single().Id;
            CurriculumBoardDto edit = new() { Id = id, Slug = "cambridge", Name = "Cambridge International" };

            Assert.True((await Admin().SaveBoardFiltersAsync(id, [new() { Key = CurriculumFilterKeys.Paper, Label = "Paper", Style = CurriculumFilterStyle.Chips, IsEnabled = true }])).Data);
            Assert.Equal(id, (await Admin().SaveBoardAsync(edit, AdminId)).Data);
        }

        // Every new row gets an old id now, so the old id alone doesn't keep a row: what is placed on it does.
        [Fact]
        public async Task ARowIsKeptOnlyWhileSomethingUsesIt()
        {
            var now = DateTimeOffset.UtcNow;
            await context.Set<CurriculumBoard>().AddRangeAsync(
                new CurriculumBoard { Id = 1, Slug = "used", Name = "Used", LegacyId = 6627, CreationDate = now },
                new CurriculumBoard { Id = 2, Slug = "school", Name = "School", LegacyId = 6628, CreationDate = now },
                new CurriculumBoard { Id = 3, Slug = "unused", Name = "Unused", LegacyId = 11300, CreationDate = now });
            _ = context.Set<CurriculumQualification>().Add(new() { Id = 1, BoardId = 3, Slug = "level", Name = "Level", LegacyId = 11301, CreationDate = now });
            _ = context.Set<CurriculumSyllabus>().Add(new() { Id = 1, QualificationId = 1, Slug = "syllabus", Name = "Syllabus", LegacyId = 11302, CreationDate = now });
            await context.Set<CurriculumTopic>().AddRangeAsync(
                new CurriculumTopic { Id = 1, SyllabusId = 1, Name = "Tagged", LegacyId = 11303, CreationDate = now },
                new CurriculumTopic { Id = 2, SyllabusId = 1, Name = "Free", LegacyId = 11304, CreationDate = now });
            await context.Set<CurriculumDocumentType>().AddRangeAsync(
                new CurriculumDocumentType { Id = 1, Code = CurriculumDocumentCodes.MarkSchemeCode, Name = "Mark scheme" },
                new CurriculumDocumentType { Id = 2, Code = "in", Name = "Insert", LegacyId = 6351 },
                new CurriculumDocumentType { Id = 3, Code = "gt", Name = "Grade thresholds", LegacyId = 11305 });
            _ = await context.SaveChangesAsync();
            _ = context.Set<GamaEdtech.Domain.Entity.PastPaper>().Add(new()
            {
                Id = 1,
                Title = "Paper",
                CurriculumBoardId = 1,
                CreationDate = now,
                SyncDate = now,
                Files = [new() { Kind = PastPaperFileKind.Extra, Path = "i.pdf", Extension = "pdf", CurriculumDocumentTypeId = 2 }],
            });
            _ = context.Set<SchoolQualification>().Add(new() { SchoolId = 5, BoardId = 2, CreationDate = now });
            _ = context.Set<CurriculumContentTopic>().Add(new() { ContentKind = CurriculumContentKind.Tutorial, ContentId = 1, TopicId = 1 });
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var admin = Admin();
            Assert.Equal(OperationResult.NotValid, (await admin.DeleteBoardAsync(1)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await admin.DeleteBoardAsync(2)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await admin.DeleteTopicAsync(1)).OperationResult);
            Assert.True((await admin.DeleteTopicAsync(2)).Data);
            Assert.Equal(OperationResult.NotValid, (await admin.DeleteDocumentTypeAsync(1)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await admin.DeleteDocumentTypeAsync(2)).OperationResult);
            Assert.True((await admin.DeleteDocumentTypeAsync(3)).Data);

            // Emptied from the bottom up, the unused board goes.
            context.Set<CurriculumContentTopic>().RemoveRange(context.Set<CurriculumContentTopic>());
            _ = await context.SaveChangesAsync();
            Assert.True((await admin.DeleteTopicAsync(1)).Data);
            Assert.True((await admin.DeleteSyllabusAsync(1)).Data);
            Assert.True((await admin.DeleteQualificationAsync(1)).Data);
            Assert.True((await admin.DeleteBoardAsync(3)).Data);
        }

        // A bot that misses a board and makes it again (three BISE Barishal boards on 2026-12-02) is refused.
        [Fact]
        public async Task ABoardNameIsUsedOnce()
        {
            var admin = Admin();
            var barishal = (await admin.SaveBoardAsync(new() { Slug = "bise-barishal", Name = "Board of Intermediate and Secondary Education, Barishal", ShortName = "BISE Barishal" }, AdminId)).Data;
            var again = await admin.SaveBoardAsync(new() { Slug = "bise-barishal-2", Name = "Board of Intermediate and Secondary Education  Barishal" }, AdminId);
            Assert.Equal(OperationResult.Duplicate, again.OperationResult);
            Assert.Equal("name", again.Errors!.Single().Reference);
            Assert.Equal("shortName", (await admin.SaveBoardAsync(new() { Slug = "barishal", Name = "Barishal board", ShortName = "bise-barishal" }, AdminId)).Errors!.Single().Reference);
            Assert.Equal(OperationResult.Duplicate, (await admin.SaveBoardAsync(new() { Slug = "barishal", Name = "BISE Barishal" }, AdminId)).OperationResult);

            // Its own name is no clash when it is edited, and another board's name is free once it is changed.
            Assert.Equal(barishal, (await admin.SaveBoardAsync(new() { Id = barishal, Slug = "bise-barishal", Name = "Board of Intermediate and Secondary Education, Barishal", ShortName = "BISE Barishal" }, AdminId)).Data);
            Assert.True((await admin.SaveBoardAsync(new() { Slug = "bise-dhaka", Name = "Board of Intermediate and Secondary Education, Dhaka", ShortName = "BISE Dhaka" }, AdminId)).Data > 0);
        }

        [Fact]
        public async Task ANewBoardWithNoOrderGoesLast()
        {
            var admin = Admin();
            var first = (await admin.SaveBoardAsync(new() { Slug = "zeta", Name = "Zeta", ListOrder = 5 }, AdminId)).Data;
            var added = (await admin.SaveBoardAsync(new() { Slug = "alpha", Name = "Alpha" }, AdminId)).Data;
            var placed = (await admin.SaveBoardAsync(new() { Slug = "beta", Name = "Beta", ListOrder = 2 }, AdminId)).Data;

            Assert.Equal([placed, first, added], (await admin.GetBoardsAsync()).Data!.Select(t => t.Id));

            // An edit keeps the order it is given, 0 included.
            _ = await admin.SaveBoardAsync(new() { Id = added, Slug = "alpha", Name = "Alpha", ListOrder = 0 }, AdminId);
            Assert.Equal(added, (await admin.GetBoardsAsync()).Data![0].Id);
        }

        [Fact]
        public async Task AnAdminSetsTheBoardsOrder()
        {
            var admin = Admin();
            var a = (await admin.SaveBoardAsync(new() { Slug = "a", Name = "A" }, AdminId)).Data;
            var b = (await admin.SaveBoardAsync(new() { Slug = "b", Name = "B" }, AdminId)).Data;
            var c = (await admin.SaveBoardAsync(new() { Slug = "c", Name = "C" }, AdminId)).Data;

            Assert.True((await admin.ReorderBoardsAsync([c, a, b], AdminId)).Data);
            Assert.Equal([c, a, b], (await admin.GetBoardsAsync()).Data!.Select(t => t.Id));
            Assert.Equal(0, context.Set<CurriculumBoard>().Single(t => t.Id == c).ListOrder);

            // Every board once, or nothing changes.
            Assert.Equal(OperationResult.NotValid, (await admin.ReorderBoardsAsync([a, b], AdminId)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await admin.ReorderBoardsAsync([a, a, b], AdminId)).OperationResult);
            Assert.Equal([c, a, b], (await admin.GetBoardsAsync()).Data!.Select(t => t.Id));
        }

        [Fact]
        public async Task ATabBackAtItsDefaultIsNotStored()
        {
            var admin = Admin();
            var board = (await admin.SaveBoardAsync(new() { Slug = "ib", Name = "IB" }, AdminId)).Data;
            var other = (await admin.SaveBoardAsync(new() { Slug = "aqa", Name = "AQA" }, AdminId)).Data;

            Assert.True((await admin.SaveBoardLinksAsync(board, new()
            {
                Tabs = [new() { Tab = CurriculumContentTab.PastPapers, Scope = CurriculumLinkScope.Own }, new() { Tab = CurriculumContentTab.Exams, Scope = CurriculumLinkScope.All }],
                LinkOrder = [other],
            })).Data);
            _ = Assert.Single(context.Set<CurriculumBoardTab>());

            var detail = (await admin.GetBoardAsync(board)).Data!;
            Assert.Equal(CurriculumLinkScope.Own, detail.Tabs.Single(t => t.Tab == CurriculumContentTab.PastPapers).Scope);
            Assert.True(detail.Tabs.Single(t => t.Tab == CurriculumContentTab.Exams).IsDefault);
            Assert.Equal([other], detail.LinkOrder);
            Assert.Equal(OperationResult.NotValid, (await admin.SaveBoardLinksAsync(board, new() { LinkOrder = [board] })).OperationResult);
        }

        [Fact]
        public async Task ABoardsSeoTemplateWinsOverTheDefault()
        {
            var admin = Admin();
            var board = (await admin.SaveBoardAsync(new() { Slug = "necta", Name = "NECTA" }, AdminId)).Data;
            _ = await admin.SaveSeoTemplateAsync(new() { Page = CurriculumSeoPage.TutorialList, TitleTemplate = "{board} notes || Notes", DescriptionTemplate = "About {board}." }, AdminId);
            var own = (await admin.SaveSeoTemplateAsync(new() { BoardId = board, Page = CurriculumSeoPage.TutorialList, TitleTemplate = "{board} revision", DescriptionTemplate = "Revise {board}." }, AdminId)).Data;

            Dictionary<string, string?> values = new() { ["board"] = "NECTA" };
            Assert.Equal("NECTA revision", (await Reader().GetSeoAsync(board, CurriculumSeoPage.TutorialList, values)).Data!.Title);
            Assert.Equal("NECTA notes", (await Reader().GetSeoAsync(null, CurriculumSeoPage.TutorialList, values)).Data!.Title);

            Assert.True((await admin.DeleteSeoTemplateAsync(own)).Data);
            Assert.Equal("NECTA notes", (await Reader().GetSeoAsync(board, CurriculumSeoPage.TutorialList, values)).Data!.Title);
            var global = context.Set<CurriculumSeoTemplate>().Single().Id;
            Assert.Equal(OperationResult.NotValid, (await admin.DeleteSeoTemplateAsync(global)).OperationResult);
        }

        private CurriculumAdminService Admin() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumAdminService>.Instance));

        private CurriculumService Reader() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumService>.Instance));

        private static async Task<int> TopicAsync(CurriculumAdminService admin, int boardId, string name)
        {
            var qualification = (await admin.SaveQualificationAsync(new() { BoardId = boardId, Slug = "q", Name = "Q" }, AdminId)).Data;
            var syllabus = (await admin.SaveSyllabusAsync(new() { QualificationId = qualification, Slug = "maths", Name = "Maths" }, AdminId)).Data;
            return (await admin.SaveTopicAsync(new() { SyllabusId = syllabus, Name = name }, AdminId)).Data;
        }
    }
}
