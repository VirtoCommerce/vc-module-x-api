using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Moq;
using OpenIddict.Abstractions;
using VirtoCommerce.CustomerModule.Core.Model;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.OpenIddict;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Data.Security.OpenIddict;
using Xunit;
using ModuleConstants = VirtoCommerce.Xapi.Core.ModuleConstants;

namespace VirtoCommerce.Xapi.Tests.Security
{
    // A vc-shell application signs a contact in for the platform cookie and names no store. That sign-in must pass,
    // while a token sign-in without a store, and a sign-in that names a store the user does not belong to, are still
    // refused.
    public class ContactSignInValidatorTests
    {
        // OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, the scheme /connect/token sets; written out because
        // the test project does not reference OpenIddict.Server.AspNetCore
        private const string TokenScheme = "OpenIddict.Server.AspNetCore";
        private const string UserStoreId = "user-store";
        private const string OtherStoreId = "other-store";

        [Fact]
        public async Task ValidateAsync_CookieSignInWithoutStore_ReturnsNoErrors()
        {
            var sut = CreateSut();

            var errors = await sut.ValidateAsync(CreateContext(IdentityConstants.ApplicationScheme, storeId: null));

            errors.Should().BeEmpty();
        }

        [Fact]
        public async Task ValidateAsync_TokenSignInWithoutStore_ReturnsUserCannotLoginInStore()
        {
            var sut = CreateSut();

            var errors = await sut.ValidateAsync(CreateContext(TokenScheme, storeId: null));

            errors.Select(x => x.Code).Should().Equal(ErrorDescriber.UserCannotLoginInStore().Code);
        }

        [Fact]
        public async Task ValidateAsync_CookieSignInWithOtherStore_ReturnsUserCannotLoginInStore()
        {
            var sut = CreateSut();

            var errors = await sut.ValidateAsync(CreateContext(IdentityConstants.ApplicationScheme, OtherStoreId));

            errors.Select(x => x.Code).Should().Equal(ErrorDescriber.UserCannotLoginInStore().Code);
        }

        private static ContactSignInValidator CreateSut()
        {
            var memberService = new Mock<IMemberService>();
            memberService
                .Setup(x => x.GetByIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(new Contact());

            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.Is<IList<string>>(ids => ids.Contains(OtherStoreId)), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync(new List<Store> { new() { Id = OtherStoreId, TrustedGroups = new List<string>() } });

            return new ContactSignInValidator(storeService.Object, memberService.Object);
        }

        private static TokenRequestContext CreateContext(string authenticationScheme, string storeId)
        {
            var request = new OpenIddictRequest();
            if (storeId != null)
            {
                request.SetParameter(ModuleConstants.Parameters.StoreId, storeId);
            }

            return new TokenRequestContext
            {
                AuthenticationScheme = authenticationScheme,
                Request = request,
                User = new ApplicationUser { MemberId = "contact", StoreId = UserStoreId },
                SignInResult = SignInResult.Success,
                DetailedErrors = true,
            };
        }
    }
}
