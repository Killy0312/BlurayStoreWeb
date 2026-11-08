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

        // Tự động khởi tạo 3 tài khoản mẫu (Admin, Kho, Khách) và Mã giảm giá nếu CSDL chưa có
        private async Task EnsureSeedAccountsAsync()
        {
            if (!await _context.Users.AnyAsync())
            {
                var seedUsers = new List<User>
                {
                    new User
                    {
                        FullName = "Quản trị viên Hệ thống",
                        Email = "admin@bluray.vn",
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
                        Phone = "0901234567",
                        Address = "Quận 12, TP.HCM",
                        Role = "Admin",
                        VipPoints = 500000
                    },
                    new User
                    {
                        FullName = "Nhân viên Quản lý Kho",
                        Email = "kho@bluray.vn",
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
                        Phone = "0902345678",
                        Address = "Kho trung tâm TP.HCM",
                        Role = "WarehouseStaff",
                        VipPoints = 0
                    },
                    new User
                    {
                        FullName = "Phạm Gia Phú (Khách VIP)",
                        Email = "khachhang@bluray.vn",
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
                        Phone = "0909888777",
                        Address = "Củ Chi, TP.HCM",
                        Role = "Customer",
                        VipPoints = 150000 // Có sẵn 150.000đ điểm tích lũy VIP để test Luồng 4a
                    }
                };
                _context.Users.AddRange(seedUsers);
                await _context.SaveChangesAsync();
            }

            if (!await _context.Coupons.AnyAsync())
            {
                _context.Coupons.Add(new Coupon
                {
                    CouponCode = "BLURAY4K",
                    DiscountAmount = 200000,
                    MinOrderValue = 500000,
                    ExpiryDate = DateTime.Now.AddMonths(6),
                    IsActive = true
                });
                await _context.SaveChangesAsync();
            }
        }

        [HttpGet]
        public async Task<IActionResult> Login()
        {
            await EnsureSeedAccountsAsync();
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Login(string email, string password)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == email && u.IsActive);

            // Kiểm tra mật khẩu băm bằng BCrypt (NFR-04)
            if (user == null || !BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
            {
                ViewBag.Error = "Email hoặc mật khẩu không chính xác!";
                return View();
            }

            // Lưu thông tin định danh và phân quyền vào Session (HttpOnly Cookie)
            HttpContext.Session.SetInt32("UserId", user.UserId);
            HttpContext.Session.SetString("FullName", user.FullName);
            HttpContext.Session.SetString("Role", user.Role);

            // Điều hướng theo đúng tác nhân (Actor) trong SRS
            if (user.Role == "Admin")
                return RedirectToAction("Index", "Home");
            if (user.Role == "WarehouseStaff")
                return RedirectToAction("Index", "Home");

            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Register(string fullName, string email, string password, string phone, string address)
        {
            if (await _context.Users.AnyAsync(u => u.Email == email))
            {
                ViewBag.Error = "Email này đã được đăng ký!";
                return View();
            }

            var newUser = new User
            {
                FullName = fullName,
                Email = email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password), // Mã hóa một chiều BCrypt
                Phone = phone,
                Address = address,
                Role = "Customer",
                VipPoints = 0,
                IsActive = true
            };

            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Đăng ký tài khoản thành công! Vui lòng đăng nhập.";
            return RedirectToAction("Login");
        }

        public IActionResult Logout()
        {
            HttpContext.Session.Clear();
            return RedirectToAction("Index", "Home");
        }
    }
}