using ActualLab.Fusion.Authentication.Services;

namespace MemeApp.Users.Core;

internal class DbSessionInfoRepo(
    DbAuthService<UsersDbContext>.Options _settings, 
    IServiceProvider _services)
    : DbSessionInfoRepo<UsersDbContext, DbSessionInfo, long>(_settings, _services);
