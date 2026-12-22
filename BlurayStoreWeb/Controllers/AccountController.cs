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

            // So khớp mật khẩu trong CSDL
            if (user == null || !BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
            {
                ViewBag.Error = "Email hoặc mật khẩu không chính xác.";
                return View();
            }

            // Lưu thông tin phiên làm việc vào Session
            string roleName = (user.Role ?? "Customer").Trim();
            HttpContext.Session.SetInt32("UserId", user.UserId);
            HttpContext.Session.SetString("FullName", user.FullName);
            HttpContext.Session.SetString("Role", roleName);

            // Kiểm tra phân quyền trong CSDL và điều hướng luồng
            if (roleName.Equals("Admin", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Dashboard", "Admin");

            if (roleName.Equals("WarehouseStaff", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Index", "Warehouse");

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

            // Tìm tài khoản đã tồn tại trong cơ sở dữ liệu
            string normalizedEmail = email.Trim().ToLower();
            bool emailExists = await _context.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail);
            if (emailExists)
            {
                ViewBag.Error = "Email này đã được đăng ký. Vui lòng dùng email khác.";
                return View();
            }
            //Tạo tài khoản
            var newUser = new User
            {
                FullName = fullName.Trim(),
                Email = normalizedEmail,
            //Mã hóa mk Hash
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