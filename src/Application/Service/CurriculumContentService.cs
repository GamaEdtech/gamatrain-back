namespace GamaEdtech.Application.Service
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Curriculum;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Logging;


    public sealed class CurriculumContentService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<CurriculumContentService>> logger)
        : ServiceBase<CurriculumContentService>(unitOfWorkProvider, httpContextAccessor, logger), ICurriculumContentService
    {
        public CurriculumStatusDto GetStatus() => new()
        {
            // Always on since gama-api is gone; kept in the answer for the admin panel.
            ReadNative = true,
            WriteNative = true,
        };
    }
}
