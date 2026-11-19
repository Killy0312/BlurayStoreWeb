using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class AccountController : Controller
    {
        private readonly BlurayStoreDbContext _context;

        public AccountController(BlurayStoreDbContext context)
        {
            _context = context;
        }

        // Hiển thị trang Đăng nhập
        [HttpGet]
        public IActionResult Login()
        {
            return View();
        }

        // Xử lý Đăng nhập trực tiếp từ bảng Users trong SQL Server
        [HttpPost]
        public async Task<IActionResult> Login(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "Vui lòng nhập đầy đủ email và mật khẩu.";
                return View();
            }

            string normalizedEmail = email.Trim().ToLower();
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail && u.IsActive);

            if (user == null || !BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
            {
                ViewBag.Error = "Email hoặc mật khẩu không chính xác.";
                return View();
            }

            HttpContext.Session.SetInt32("UserId", user.UserId);
            HttpContext.Session.SetString("FullName", user.FullName);
            HttpContext.Session.SetString("Role", user.Role);

            return RedirectToAction("Index", "Home");
        }

        // Hiển thị trang Đăng ký
        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        // Xử lý Đăng ký và lưu tài khoản mới xuống SQL Server
        [HttpPost]
        public async Task<IActionResult> Register(string fullName, string email, string password, string phone, string address)
        {
            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "Vui lòng điền đầy đủ họ tên, email và mật khẩu.";
                return View();
            }

            string normalizedEmail = email.Trim().ToLower();
            bool emailExists = await _context.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail);
            if (emailExists)
            {
                ViewBag.Error = "Email này đã được đăng ký. Vui lòng dùng email khác.";
                return View();
            }

            var newUser = new User
            {
                FullName = fullName.Trim(),
                Email = normalizedEmail,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
                Phone = phone?.Trim(),
                Address = address?.Trim(),
                Role = "Customer",
                VipPoints = 0,
                IsActive = true,
                CreatedAt = DateTime.Now
            };

            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Đăng ký tài khoản thành công! Vui lòng đăng nhập.";
            return RedirectToAction("Login");
        }

        // Đăng xuất và xóa phiên làm việc
        public IActionResult Logout()
        {
            HttpContext.Session.Clear();
            return RedirectToAction("Index", "Home");
        }
    }
}