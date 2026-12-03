namespace GamaEdtech.Infrastructure.EntityFramework.Context
{
    using GamaEdtech.Domain.Entity.Identity;

    using GamaEdtech.Common.DataAnnotation;

    using global::EntityFramework.Exceptions.SqlServer;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.DependencyInjection;

    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;

    [ServiceLifetime(ServiceLifetime.Transient, "System.IServiceProvider,System.ComponentModel")]
    public class ApplicationDBContext(IServiceProvider serviceProvider) : Common.DataAccess.Context.IdentityEntityContext<ApplicationDBContext, ApplicationUser, ApplicationRole,
        long, ApplicationUserClaim, ApplicationUserRole, ApplicationUserLogin, ApplicationRoleClaim, ApplicationUserToken, ApplicationUserPasskey>(serviceProvider)
    {
        protected override Assembly EntityAssembly => typeof(ApplicationUser).Assembly;

        // A new curriculum row gets its old id (CurriculumLegacyIdAssigner); content's curriculum keys are written with it, and
        // its topics once it has its id (CurriculumKeys).
        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            CurriculumLegacyIdAssigner.Assign(this);
            var pending = CurriculumKeys.Prepare(this);
            var saved = base.SaveChanges(acceptAllChangesOnSuccess);
            var papers = CurriculumKeys.WritePapers(pending.Papers);
            var topics = CurriculumKeys.WriteTopics(this, pending.Topics);
            var more = papers || topics;
            return more ? saved + base.SaveChanges(acceptAllChangesOnSuccess) : saved;
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            CurriculumLegacyIdAssigner.Assign(this);
            var pending = CurriculumKeys.Prepare(this);
            var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            var papers = CurriculumKeys.WritePapers(pending.Papers);
            var topics = CurriculumKeys.WriteTopics(this, pending.Topics);
            var more = papers || topics;
            return more ? saved + await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken) : saved;
        }

        protected override void OnConfiguring([NotNull] DbContextOptionsBuilder optionsBuilder)
        {
            base.OnConfiguring(optionsBuilder);

            _ = Environment.GetEnvironmentVariable("Test") == "True"
                ? optionsBuilder.UseInMemoryDatabase(Guid.NewGuid().ToString(), t => _ = t.EnableNullChecks(true))
                : optionsBuilder.UseSqlServer(ConnectionName, t =>
                {
                    _ = t.CommandTimeout((int)TimeSpan.FromMinutes(5).TotalSeconds);
                    _ = t.UseNetTopologySuite();
                });

            _ = optionsBuilder.UseExceptionProcessor();
        }
    }
}
