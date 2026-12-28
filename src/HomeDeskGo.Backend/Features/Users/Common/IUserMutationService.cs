using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Users;

namespace HomeDeskGo.Backend.Features.Users.Common;

public interface IUserMutationService
{
    Task<Response> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken);
    Task<Response> UpdateAsync(string id, CreateUserRequest request, CancellationToken cancellationToken);
    Task<Response> UpdateEmailAsync(string id, string email, CancellationToken cancellationToken);
}
