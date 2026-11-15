using Database.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.Dto;
using Service.Interfaces;

namespace Database.Repositories;

public sealed class UserRepository(AppDbContext database) : IUserRepository
{
    public async Task<ApplicationUser> GetOrCreateAsync(
        string issuer, string subject, string displayName, CancellationToken cancellationToken)
    {
        var matchingUsers = database.Users.Where(user =>
            user.OidcIssuer == issuer && user.OidcSubject == subject);
        var existingUser = await matchingUsers.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (existingUser is null)
        {
            var newUser = new User
            {
                OidcIssuer = issuer,
                OidcSubject = subject,
                DisplayName = displayName,
                Role = "pending",
                IsActive = true
            };
            database.Users.Add(newUser);
            try
            {
                await database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                   {
                       SqlState: PostgresErrorCodes.UniqueViolation,
                       ConstraintName: "users_oidc_issuer_oidc_subject_key"
                   })
            {
                database.Entry(newUser).State = EntityState.Detached;
                await matchingUsers.AsNoTracking().SingleAsync(cancellationToken);
            }
        }

        await matchingUsers.ExecuteUpdateAsync(setters => setters.SetProperty(user => user.DisplayName, displayName), cancellationToken);

        return await matchingUsers.AsNoTracking()
            .Select(user => new ApplicationUser(user.Id, user.DisplayName, user.Role, user.IsActive == true))
            .SingleAsync(cancellationToken);
    }
}
