namespace GamaEdtech.Presentation.Api
{
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;

    using Asp.Versioning;
    using Asp.Versioning.ApiExplorer;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Common.Startup;

    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Presentation.Mcp;

    using Hangfire;

    using HealthChecks.UI.Client;

    using Microsoft.Extensions.Caching.StackExchangeRedis;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.OpenApi.Models;

    using StackExchange.Redis;

    public class Startup(IConfiguration configuration)
        : Startup<ApplicationUser, ApplicationRole>(new StartupOption
        {
            Configuration = configuration,
            DefaultNamespace = DefaultNamespace,
            Localization = true,
            Authentication = true,
            Https = true,
            ErrorCodePrefix = "GAMA",
            Identity = true,
        })
    {
        public const string DefaultNamespace = "GamaEdtech";
        private const string AllowCorsPolicy = "allowCorsPolicy";

        /// <summary>For public, cacheable GETs (search): any origin, no credentials, so the answer doesn't depend on the
        /// caller and Cloudflare can hand the same copy to everyone.</summary>
        public const string PublicCorsPolicy = "publicCorsPolicy";

        public static Lazy<IServiceProvider?> Services
        {
            get
            {
                if (Globals.CurrentCulture.TwoLetterISOLanguageName.Equals("fa", StringComparison.OrdinalIgnoreCase))
                {
                    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Globals.GetCulture(Globals.CurrentCulture);
                }
                return field;
            }
        } = new(Common.Hosting.Host.CreateHost<Startup>([])?.Services);

        protected override void ConfigureServicesCore(IServiceCollection services, IMvcBuilder mvcBuilder)
        {
            _ = services.AddHangfire(t => t
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UseSqlServerStorage(Configuration.GetValue<string>("Connection:ConnectionString")));
            _ = services.AddHangfireServer();
            _ = services.AddSingleton<IJobScheduler, HangfireJobScheduler>();

            // One Redis connection, shared by the distributed cache and ICacheProvider's single-step operations.
            _ = services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(Configuration.GetValue<string>("Cache:Configuration")!));
            _ = services.AddStackExchangeRedisCache(options => options.InstanceName = Configuration.GetValue<string>("Cache:InstanceName"));
            _ = services.AddOptions<RedisCacheOptions>().Configure<IServiceProvider>((options, provider) =>
                options.ConnectionMultiplexerFactory = () => Task.FromResult(provider.GetRequiredService<IConnectionMultiplexer>()));
            _ = services.AddOutputCache();

            _ = services.AddApiVersioning(config =>
            {
                config.DefaultApiVersion = new ApiVersion(1, 0);
                config.AssumeDefaultVersionWhenUnspecified = true;
                config.ReportApiVersions = true;
                config.ApiVersionReader = new UrlSegmentApiVersionReader();
            }).AddMvc().AddApiExplorer(setup =>
            {
                setup.GroupNameFormat = "'v'VVV";
                setup.SubstituteApiVersionInUrl = true;
            });

            _ = services.ConfigureSwagger(DefaultNamespace, options =>
            {
                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    In = ParameterLocation.Header,
                    Description = "Please enter into field the word 'Bearer' following by space and Token",
                    Name = "Authorization",
                    Type = SecuritySchemeType.Http,
                    Scheme = "Bearer",
                });

                options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
                {
                    In = ParameterLocation.Header,
                    Description = "Please enter into field the word 'ApiKey' following by space and Token",
                    Name = "Authorization",
                    Type = SecuritySchemeType.ApiKey,
                    Scheme = "ApiKey",
                });

                options.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    {
                          new OpenApiSecurityScheme
                          {
                              Reference = new OpenApiReference
                              {
                                  Type = ReferenceType.SecurityScheme,
                                  Id = "Bearer",
                              }
                          },
                         Array.Empty<string>()
                    },
                    {
                          new OpenApiSecurityScheme
                          {
                              Reference = new OpenApiReference
                              {
                                  Type = ReferenceType.SecurityScheme,
                                  Id = "ApiKey",
                              }
                          },
                         Array.Empty<string>()
                    },
                });

                var apiVersionDescriptionProvider = services.BuildServiceProvider().GetRequiredService<IApiVersionDescriptionProvider>();
                foreach (var description in apiVersionDescriptionProvider.ApiVersionDescriptions)
                {
                    var info = new OpenApiInfo()
                    {
                        Title = "GamaEdtech",
                        Version = description.ApiVersion.ToString()
                    };

                    if (description.IsDeprecated)
                    {
                        info.Description += " This API version has been deprecated. Please use one of the new APIs available from the explorer.";
                    }

                    options.SwaggerDoc(description.GroupName, info);
                }
            });

            var urls = Configuration.GetSection("CorsUrls").GetChildren().Select(t => t.Value).ToArray();
            _ = services.AddCors(options =>
            {
                options.AddPolicy(name: AllowCorsPolicy,
                    policy => policy
                    .WithOrigins(urls!)
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    // exams/export: the file name and the charge outcome, readable by the frontend's fetch.
                    .WithExposedHeaders("Content-Disposition", "X-Export-Points", "X-Export-Paid-By", "X-Export-Already-Purchased")
                    .AllowCredentials());
                options.AddPolicy(name: PublicCorsPolicy, policy => policy.AllowAnyOrigin().WithMethods("GET").AllowAnyHeader());
            });

            _ = services.ConfigureApplicationCookie(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.None;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.ExpireTimeSpan = ApiDataProtectorTokenProviderOptions.GetTokenLifespan(Configuration);

                options.Events.OnRedirectToLogin = (context) =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.AccessControlAllowCredentials = "true";
                    context.Response.Headers.AccessControlAllowHeaders = "*";
                    context.Response.Headers.AccessControlAllowMethods = "*";
                    context.Response.Headers.AccessControlAllowOrigin = context.Request.Headers.Origin;
                    context.Response.Headers.Vary = "Origin";
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = (context) =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.Headers.AccessControlAllowCredentials = "true";
                    context.Response.Headers.AccessControlAllowHeaders = "*";
                    context.Response.Headers.AccessControlAllowMethods = "*";
                    context.Response.Headers.AccessControlAllowOrigin = context.Request.Headers.Origin;
                    context.Response.Headers.Vary = "Origin";
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = async (context) =>
                {
                    ArgumentNullException.ThrowIfNull(context);
                    await context.HttpContext.RequestServices.GetRequiredService<IIdentityService>().ValidatePrincipalAsync(context);
                };
            });

            _ = services.AddHealthChecks()
                .AddSqlServer(Configuration.GetValue<string>("Connection:ConnectionString")!)
                .AddPrivateMemoryHealthCheck(long.MaxValue)
                .AddHangfire(t => t.MaximumJobsFailed = 5)
                .AddRedis(Configuration.GetValue<string>("Cache:Configuration")!);

            _ = services.AddHealthChecksUI(t => _ = t.AddHealthCheckEndpoint("endpoint1", "healthz")).AddInMemoryStorage();

            _ = services.AddGamaMcp(Configuration);
        }

        protected override void ConfigureCore([NotNull] IApplicationBuilder app, IWebHostEnvironment env)
        {
            _ = app.UseSwagger();
            _ = app.UseSwaggerUI(options =>
            {
                options.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.None);

                var apiVersionDescriptionProvider = app.ApplicationServices.GetRequiredService<IApiVersionDescriptionProvider>();
                for (var i = 0; i < apiVersionDescriptionProvider.ApiVersionDescriptions.Count; i++)
                {
                    var description = apiVersionDescriptionProvider.ApiVersionDescriptions[i];
                    options.SwaggerEndpoint($"/swagger/{description.GroupName}/swagger.json",
                        description.GroupName.ToUpperInvariant());
                }
            });
            _ = app.UseCors(AllowCorsPolicy);
            _ = app.UseCookiePolicy(new CookiePolicyOptions { Secure = CookieSecurePolicy.Always });

            _ = app.UseOutputCache();
            _ = app.UseHealthChecks("/health");
            _ = app.UseHealthChecks("/healthz", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions() { ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse });

            // No DashboardOptions at all previously meant Hangfire's own default
            // (LocalRequestsOnlyAuthorizationFilter), which is meaningless behind this app's reverse-proxy
            // topology - see HangfireDashboardAuthorizationFilter's doc comment. Found live (2026-08-22): fully
            // public, no login, on both production and sandbox.
            _ = app.UseHangfireDashboard("/hangfire", new DashboardOptions
            {
                AsyncAuthorization = [new HangfireDashboardAuthorizationFilter()],
            });

            _ = app.UseEndpoints(t => _ = t.MapHealthChecksUI(t =>
            {
                t.UIPath = "/health/details";
                t.UseRelativeApiPath = false;
                t.UseRelativeWebhookPath = false;
                t.UseRelativeResourcesPath = false;
            })
                .RequireAuthorization());

            RecurringJob.AddOrUpdate<ISchoolService>("UpdateSchoolScore", t => t.UpdateSchoolScoreAsync(), Cron.Weekly(DayOfWeek.Sunday, 2, 0));
            RecurringJob.AddOrUpdate<ISchoolService>("UpdateSchoolCommentReactions", t => t.UpdateSchoolCommentReactionsAsync(null), Cron.Daily(0, 5));
            RecurringJob.AddOrUpdate<IPostService>("UpdatePostReactions", t => t.UpdatePostReactionsAsync(null), Cron.Daily(0, 10));
            RecurringJob.AddOrUpdate<ISchoolService>("RemoveOldRejectedSchoolImages", t => t.RemoveOldRejectedSchoolImagesAsync(), Cron.Daily(0, 15));
            RecurringJob.AddOrUpdate<ISchoolService>("RemoveOldConfirmedSchoolImageFiles", t => t.RemoveOldConfirmedSchoolImageFilesAsync(), Cron.Daily(0, 45));
            RecurringJob.RemoveIfExists("FetchCoreBoards");
            RecurringJob.RemoveIfExists("SyncCoreBoards");
            RecurringJob.AddOrUpdate<IIdentityService>("UpdateOrphanUsers", t => t.UpdateOrphanUsersAsync(), Cron.Daily(0, 25));
            RecurringJob.AddOrUpdate<IGlobalService>("GenerateSiteMap", t => t.GenerateSiteMapAsync(), Cron.Daily(0, 30));
            // The linked lists' rows (docs/business/curriculum.md, "Linked lists"): the save hook keeps them current, this repairs a miss.
            RecurringJob.AddOrUpdate<ICurriculumAdminService>("SyncCurriculumPlacements", t => t.SyncContentPlacementsAsync(), Cron.Daily(0, 50));
            RecurringJob.AddOrUpdate<IPostService>("UpdatePostCommentReactions", t => t.UpdatePostCommentReactionsAsync(null), Cron.Daily(0, 35));
            RecurringJob.AddOrUpdate<ISubscriptionQuotaService>("ExpireOverdueSubscriptions", t => t.ExpireOverdueSubscriptionsAsync(), Cron.Daily(0, 40));
            // Safety net for the checkout webhook: completes checkouts that were paid but never confirmed.
            RecurringJob.AddOrUpdate<IPaymentService>("CompletePendingPayments", t => t.CompletePendingPaymentsAsync(), Cron.Hourly(50));

            // Hourly: asks Stripe how closed first-subscription checkouts ended (card tried, why it was refused, its country) for
            // the admin's purchase funnel; older payments are filled the same way, newest first. Read-only at Stripe.
            RecurringJob.AddOrUpdate<ICheckoutInsightService>("EnrichCheckouts", t => t.EnrichCheckoutsAsync(), Cron.Hourly(55));
            // Teacher invite program (docs/business/referrals.md): the inviter's share of new paid subscription payments, and the
            // offer emails for users who just became teachers.
            RecurringJob.AddOrUpdate<IReferralService>("AccrueReferralCommissions", t => t.AccrueSubscriptionCommissionsAsync(), "*/15 * * * *");
            RecurringJob.AddOrUpdate<IReferralService>("SendReferralOfferEmails", t => t.SendPendingOfferEmailsAsync(), "*/10 * * * *");
            // Raw cron ("0 1,13 * * *" = minute 0, hour 1 or 13) rather than Cron.Daily, which only takes one
            // hour/minute pair - runs twice a day, 12h apart, instead of once, raising the daily nudge-send
            // ceiling (Nudges:MaxSendsPerRun applies per run, so two runs roughly double the daily throughput)
            // so a large eligible backlog clears faster. Safe to run twice within the same calendar day: a user
            // nudged in the first run has their UserNudgeLog.LastSentDate set to "now", which excludes them
            // from the second run's own MinDaysBetweenAnyNudge (7 days) check - no double-send risk.
            RecurringJob.AddOrUpdate<INudgeService>("EvaluateAndSendNudges", t => t.EvaluateAndSendNudgesAsync(), "0 1,13 * * *");

            // Early Monday UTC, before the weekly report: closes last week's leaderboard groups (final places, the badge zone,
            // Top Scorer badges). Only groups not closed yet are touched, so the later runs only catch up after a failure.
            RecurringJob.AddOrUpdate<ILeaderboardService>("CloseLeaderboardWeeks", t => t.CloseWeeksAsync(), "10 0-5 * * 1");

            // Every hour of Monday from 06:00 UTC: each run sends last week's reports up to WeeklyReport:MaxSendsPerRun and the
            // next run carries on (one WeeklyReportLog row per user and week, so nobody gets the same week twice). Does
            // nothing unless WeeklyReport:Enabled is true, which only production sets.
            RecurringJob.AddOrUpdate<IWeeklyReportService>("SendWeeklyReports", t => t.SendWeeklyReportsAsync(), "0 6-23 * * 1");

            // Hourly: practice reminder emails go out at 18:00 in each player's own time zone, only to players who turned them
            // on, at most one a day (PracticeReminderLog). Does nothing unless PracticeReminders:Enabled is true (only production).
            RecurringJob.AddOrUpdate<IPracticeService>("SendPracticeReminders", t => t.SendRemindersAsync(), "5 * * * *");

            // Reads and podcast listens are personal history: rows older than UserActivity:RetentionDays (default 365) go daily.
            // Every 10 minutes: approved tutorial videos go up to YouTube (VideoHost:YouTube:MaxUploadsPerDay a day). Does nothing
            // until a server's own settings hold the channel's credentials. See docs/business/tutorials.md, "Videos".
            RecurringJob.AddOrUpdate<ITutorialVideoService>("PublishTutorialVideos", t => t.PublishApprovedAsync(), "*/10 * * * *");

            RecurringJob.AddOrUpdate<IUserActivityService>("DeleteOldUserActivities", t => t.DeleteOldAsync(), "30 3 * * *");
            // The copies from gama-api (removed 2026-12-01 with gama-api itself): drop their entries from Hangfire.
            foreach (var job in new[] { "ImportPastPapers", "ImportTutorials", "ImportTopicMatches", "ImportExams", "SyncLegacyTaxonomy", "CopyCurriculum", "ImportPastPaperPurchases" })
            {
                RecurringJob.RemoveIfExists(job);
            }

            // Checks the copied paper files in the private bucket and records their sizes. By hand, never scheduled.
            RecurringJob.AddOrUpdate<IPastPaperFileCheckService>("CheckPastPaperFiles", t => t.CheckAsync(), Cron.Never());
            // Manual (run from the dashboard once after release): writes image sizes into old tutorials' HTML (CLS).
            RecurringJob.AddOrUpdate<ITutorialImageSizeService>("SizeTutorialImages", t => t.FillAsync(), Cron.Never());
            // Content's curriculum keys are written on every save since 2026-12-02 (CurriculumKeys): the 15-minute job is gone.
            RecurringJob.RemoveIfExists("LinkCurriculumContent");
            // Turns the purchases copied from gama-api into ownership once their buyer has an account here.
            RecurringJob.AddOrUpdate<IPastPaperPurchaseImportService>("LinkPastPaperPurchases", t => t.LinkAsync(), Cron.Daily(1, 15));

            _ = BackgroundJob.Schedule<ISchoolService>(t => t.UpdateSchoolCommentsRatingAsync(), DateTimeOffset.Now.AddMinutes(5));
            // Idempotent: rewrites only slugs that aren't already in canonical shape (a no-op once they all are).
            _ = BackgroundJob.Schedule<IPostService>(t => t.NormalizePostSlugsAsync(), DateTimeOffset.Now.AddMinutes(5));

            // The MCP exam import, the presentation layer next to this REST API (Presentation/Mcp).
            _ = app.UseEndpoints(t => t.MapGamaMcp());
        }
    }
}
