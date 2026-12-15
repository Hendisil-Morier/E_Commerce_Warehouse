namespace ECommerceWarehouse.Application.DTOs.Identity;

public class AuthResponseDto
{
    public long UserId { get; set; }
    public string? Username { get; set; }
    public string FullName { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string? AvatarUrl { get; set; }
    public string Role { get; set; } = "Customer";
    public List<string> Roles { get; set; } = new();
    public string AccessToken { get; set; } = null!;
    public string RefreshToken { get; set; } = null!;
}
