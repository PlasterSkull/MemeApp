using ActualLab.Fusion.Authentication.Services;

namespace MemeApp.Users.Core;

internal class DbUserRepo(
    DbAuthService<UsersDbContext>.Options _options, 
    IServiceProvider _services)
    : DbUserRepo<UsersDbContext, DbMemeUser, long>(_options, _services);
