using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ExpenseTracker.Configuration;
using ExpenseTracker.Data;
using ExpenseTracker.Dtos;
using ExpenseTracker.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseTracker.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {

        app.MapPost("/register", async (RegisterUserDto registerUser, AppDbContext dbContext) =>
        {

            if (await dbContext.Users.AnyAsync(u => u.UserName == registerUser.Username || u.Email == registerUser.Email))
            {
                return Results.Problem(detail: "User already exists.", statusCode: StatusCodes.Status409Conflict);
            }

            var newUser = new User
            {
                UserName = registerUser.Username,
                Email = registerUser.Email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(registerUser.Password),

            };

            await dbContext.Users.AddAsync(newUser);
            await dbContext.SaveChangesAsync();

            return Results.Ok(new ResponseUserDto
            {
                Id = newUser.UserId,
                Username = newUser.UserName,
                Email = newUser.Email

            });

        });

        app.MapPost("/login", async (LoginDto loginDto, AppDbContext dbContext, IOptions<JwtOptions> jwtOptions) =>
        {
            string tokenString = string.Empty;
            var storedUser = await dbContext.Users.FirstOrDefaultAsync(u => u.UserName == loginDto.Username);
            if (storedUser is null)
            {
                return Results.Unauthorized();
            }
            bool isValid = BCrypt.Net.BCrypt.Verify(loginDto.Password, storedUser.PasswordHash);
            if (isValid)
            {
                var jwt = jwtOptions.Value;
                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, storedUser.UserId.ToString()),
                    new Claim(ClaimTypes.Name, storedUser.UserName)
                };

                var creds = new SigningCredentials(jwt.CreateSecurityKey(), SecurityAlgorithms.HmacSha256);

                var token = new JwtSecurityToken(
                    issuer: jwt.Issuer,
                    audience: jwt.Audience,
                    claims: claims,
                    expires: DateTime.UtcNow.AddDays(jwt.ExpireDays),
                    signingCredentials: creds
                );

                tokenString = new JwtSecurityTokenHandler().WriteToken(token);
                return Results.Ok(new { tokenString });
            }
            else
            {
                return Results.Unauthorized();
            }

        });

    }

}
