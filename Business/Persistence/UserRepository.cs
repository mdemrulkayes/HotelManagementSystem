using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Core;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Business.Persistence
{
    public class UserRepository: IUserRepository
    {
        private readonly UserManager<ApplicationUser> _userManager;

        public UserRepository(UserManager<ApplicationUser> userManager)
        {
            _userManager = userManager;
        }

        public async Task<UserDTO?> GetUserAsync(string userId)
        {
            var result = await _userManager.Users.FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == userId);
            return result?.ToDto();
        }

        public async Task<UserDTO?> GetUserByNameAsync(string userName)
        {
            var result = await _userManager.Users.FirstOrDefaultAsync(x => !x.IsDeleted && x.UserName!.ToUpper() == userName.ToUpper());
            return result?.ToDto();
        }

        public async Task<IEnumerable<UserDTO>> GetUsersAsync()
        {
            var allUsers = await _userManager.Users.Where(x => !x.IsDeleted)
                .ToListAsync();
            return allUsers.Select(x => x.ToDto()).ToList();
        }

        public async Task<IdentityResult> CreateUser(UserRequestDTO user)
        {
            var mappedUser = user.ToNewUser();
            //mappedUser.EmailConfirmed = true;
            mappedUser.PhoneNumberConfirmed = true;
            mappedUser.IsDeleted = false;

            var result = await _userManager.CreateAsync(mappedUser, user.Password);
            
            return result;
        }

        public async Task<IdentityResult> UpdateUser(string id, UserDTO user)
        {
            var userDetails = await _userManager.FindByIdAsync(id);
            var result = new IdentityResult();
            if (userDetails != null)
            {
                user.ApplyTo(userDetails);

                result = await _userManager.UpdateAsync(userDetails);
            }
            return result;

        }

        public async Task<IdentityResult> DeleteUser(string id)
        {
            var userDetails = await _userManager.FindByIdAsync(id);
            var result = new IdentityResult();
            if (userDetails != null)
            {
                userDetails.IsDeleted = true;
                result = await _userManager.UpdateAsync(userDetails);
            }

            return result;
        }

        public async Task<IdentityResult> ChangePasswordAsync(string userId, ChangePasswordModel model)
        {
            var userDetails = await _userManager.FindByIdAsync(userId);
            var result = new IdentityResult();
            if (userDetails != null)
            {
                result = await _userManager.ChangePasswordAsync(userDetails, model.OldPassword, model.NewPassword);
            }

            return result;
        }
    }
}
