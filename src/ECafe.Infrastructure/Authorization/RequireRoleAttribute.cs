using System.Globalization;
using ECafe.Domain.Enums;
using Microsoft.AspNetCore.Authorization;

namespace ECafe.Infrastructure.Authorization;

public sealed class RequireRoleAttribute : AuthorizeAttribute
{
    /// <summary>Faktiki qlobal rol sərhədini enum ilə ifadə edir; biznes permission yoxlamasını əvəz etmir.</summary>
    public RequireRoleAttribute(RoleCode role)
    {
        Roles = ((int)role).ToString(CultureInfo.InvariantCulture);
    }
}
