using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Validation;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Validation;

namespace QuroErp.Infrastructure.Tests.Common.Validation;

/// <summary>The API code value check on the test schema, for services built by hand (validation.md 2, TASK-CORE-111).</summary>
internal static class TestCodeExistence
{
    public static ICodeExistence CodeExistence(this AuthSchemaFixture db, ICompanyContext? company = null) =>
        new RepositoryCodeExistence(db.Get<ICodeExistenceRepository>(), db.Get<IUnitOfWorkFactory>(), company ?? db.Company);
}
