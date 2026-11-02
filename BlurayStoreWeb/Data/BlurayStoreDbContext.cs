using System;
using System.Collections.Generic;
using BlurayStoreWeb.Models;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Data;

public partial class BlurayStoreDbContext : DbContext
{
    public BlurayStoreDbContext()
    {
    }

    public BlurayStoreDbContext(DbContextOptions<BlurayStoreDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Brand> Brands { get; set; }

    public virtual DbSet<CartItem> CartItems { get; set; }

    public virtual DbSet<Coupon> Coupons { get; set; }

    public virtual DbSet<DiscSpecification> DiscSpecifications { get; set; }

    public virtual DbSet<Order> Orders { get; set; }

    public virtual DbSet<OrderDetail> OrderDetails { get; set; }

    public virtual DbSet<PlayerSpecification> PlayerSpecifications { get; set; }

    public virtual DbSet<Product> Products { get; set; }

    public virtual DbSet<StockReceipt> StockReceipts { get; set; }

    public virtual DbSet<StockReceiptDetail> StockReceiptDetails { get; set; }

    public virtual DbSet<SystemAuditLog> SystemAuditLogs { get; set; }

    public virtual DbSet<User> Users { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Brand>(entity =>
        {
            entity.HasKey(e => e.BrandId).HasName("PK__Brands__DAD4F05E98D48C9D");

            entity.HasIndex(e => e.BrandName, "UQ__Brands__2206CE9BB9DED373").IsUnique();

            entity.Property(e => e.BrandName).HasMaxLength(100);
            entity.Property(e => e.BrandType)
                .HasMaxLength(30)
                .IsUnicode(false);
        });

        modelBuilder.Entity<CartItem>(entity =>
        {
            entity.HasKey(e => e.CartItemId).HasName("PK__CartItem__488B0B0A242CF028");

            entity.HasIndex(e => new { e.UserId, e.ProductId }, "UQ_Cart_User_Product").IsUnique();

            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("(sysdatetime())");

            entity.HasOne(d => d.Product).WithMany(p => p.CartItems)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("FK__CartItems__Produ__71D1E811");

            entity.HasOne(d => d.User).WithMany(p => p.CartItems)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK__CartItems__UserI__70DDC3D8");
        });

        modelBuilder.Entity<Coupon>(entity =>
        {
            entity.HasKey(e => e.CouponId).HasName("PK__Coupons__384AF1BA858FB7D3");

            entity.HasIndex(e => e.CouponCode, "UQ__Coupons__D349080029E849B6").IsUnique();

            entity.Property(e => e.CouponCode)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.DiscountAmount).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.MinOrderValue).HasColumnType("decimal(18, 2)");
        });

        modelBuilder.Entity<DiscSpecification>(entity =>
        {
            entity.HasKey(e => e.ProductId).HasName("PK__DiscSpec__B40CC6CDC2C47652");

            entity.HasIndex(e => new { e.Resolution, e.AudioFormat, e.RegionCode, e.PackagingType }, "IX_DiscSpecifications_Filter");

            entity.Property(e => e.ProductId).ValueGeneratedNever();
            entity.Property(e => e.AudioFormat)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.CastMembers).HasMaxLength(300);
            entity.Property(e => e.Director).HasMaxLength(150);
            entity.Property(e => e.Hdrformat)
                .HasMaxLength(50)
                .IsUnicode(false)
                .HasColumnName("HDRFormat");
            entity.Property(e => e.PackagingType)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.RegionCode)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.Resolution)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.Subtitles).HasMaxLength(150);

            entity.HasOne(d => d.Product).WithOne(p => p.DiscSpecification)
                .HasForeignKey<DiscSpecification>(d => d.ProductId)
                .HasConstraintName("FK__DiscSpeci__Produ__619B8048");
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.HasKey(e => e.OrderId).HasName("PK__Orders__C3905BCF8C29D005");

            entity.HasIndex(e => e.OrderCode, "UQ__Orders__999B522995EFF27F").IsUnique();

            entity.Property(e => e.ContactPhone)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.CouponDiscount).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysdatetime())");
            entity.Property(e => e.OrderCode)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.OrderStatus)
                .HasMaxLength(30)
                .IsUnicode(false)
                .HasDefaultValue("Pending");
            entity.Property(e => e.PaymentMethod)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.ShippingAddress).HasMaxLength(255);
            entity.Property(e => e.ShippingCarrier).HasMaxLength(50);
            entity.Property(e => e.ShippingFee).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.SubTotal).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.TotalAmount).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.TrackingNumber)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.VatAmount).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.VipPointsUsed).HasColumnType("decimal(18, 2)");

            entity.HasOne(d => d.User).WithMany(p => p.Orders)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Orders__UserId__778AC167");
        });

        modelBuilder.Entity<OrderDetail>(entity =>
        {
            entity.HasKey(e => e.OrderDetailId).HasName("PK__OrderDet__D3B9D36CAE8EED7D");

            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18, 2)");

            entity.HasOne(d => d.Order).WithMany(p => p.OrderDetails)
                .HasForeignKey(d => d.OrderId)
                .HasConstraintName("FK__OrderDeta__Order__00200768");

            entity.HasOne(d => d.Product).WithMany(p => p.OrderDetails)
                .HasForeignKey(d => d.ProductId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__OrderDeta__Produ__01142BA1");
        });

        modelBuilder.Entity<PlayerSpecification>(entity =>
        {
            entity.HasKey(e => e.ProductId).HasName("PK__PlayerSp__B40CC6CD1F4FFE23");

            entity.Property(e => e.ProductId).ValueGeneratedNever();
            entity.Property(e => e.ConnectionPorts).HasMaxLength(200);
            entity.Property(e => e.SupportedAudioFormats).HasMaxLength(150);
            entity.Property(e => e.SupportedRegions)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.Supports4Kuhd)
                .HasDefaultValue(true)
                .HasColumnName("Supports4KUHD");

            entity.HasOne(d => d.Product).WithOne(p => p.PlayerSpecification)
                .HasForeignKey<PlayerSpecification>(d => d.ProductId)
                .HasConstraintName("FK__PlayerSpe__Produ__6754599E");
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(e => e.ProductId).HasName("PK__Products__B40CC6CD1A72AE39");

            entity.HasIndex(e => new { e.BrandId, e.ProductType, e.Price }, "IX_Products_Brand_Type");

            entity.HasIndex(e => e.Sku, "UQ__Products__CA1ECF0D1758D1CA").IsUnique();

            entity.Property(e => e.AverageCost).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysdatetime())");
            entity.Property(e => e.ImageUrl).HasMaxLength(500);
            entity.Property(e => e.MinStockAlert).HasDefaultValue(5);
            entity.Property(e => e.Price).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.ProductName).HasMaxLength(200);
            entity.Property(e => e.ProductType)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.Sku)
                .HasMaxLength(50)
                .IsUnicode(false)
                .HasColumnName("SKU");

            entity.HasOne(d => d.Brand).WithMany(p => p.Products)
                .HasForeignKey(d => d.BrandId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Products__BrandI__5812160E");
        });

        modelBuilder.Entity<StockReceipt>(entity =>
        {
            entity.HasKey(e => e.ReceiptId).HasName("PK__StockRec__CC08C4208F56511A");

            entity.HasIndex(e => e.ReceiptCode, "UQ__StockRec__1AB76D00C3C90558").IsUnique();

            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysdatetime())");
            entity.Property(e => e.ReceiptCode)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.SupplierName).HasMaxLength(150);
            entity.Property(e => e.TotalCost).HasColumnType("decimal(18, 2)");

            entity.HasOne(d => d.WarehouseStaff).WithMany(p => p.StockReceipts)
                .HasForeignKey(d => d.WarehouseStaffId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__StockRece__Wareh__05D8E0BE");
        });

        modelBuilder.Entity<StockReceiptDetail>(entity =>
        {
            entity.HasKey(e => e.ReceiptDetailId).HasName("PK__StockRec__82FADEFBE953AFCA");

            entity.Property(e => e.ImportCost).HasColumnType("decimal(18, 2)");

            entity.HasOne(d => d.Product).WithMany(p => p.StockReceiptDetails)
                .HasForeignKey(d => d.ProductId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__StockRece__Produ__0A9D95DB");

            entity.HasOne(d => d.Receipt).WithMany(p => p.StockReceiptDetails)
                .HasForeignKey(d => d.ReceiptId)
                .HasConstraintName("FK__StockRece__Recei__09A971A2");
        });

        modelBuilder.Entity<SystemAuditLog>(entity =>
        {
            entity.HasKey(e => e.LogId).HasName("PK__SystemAu__5E5486489F0773A9");

            entity.Property(e => e.ActionType)
                .HasMaxLength(100)
                .IsUnicode(false);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysdatetime())");
            entity.Property(e => e.RecordId)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.TableName)
                .HasMaxLength(50)
                .IsUnicode(false);

            entity.HasOne(d => d.User).WithMany(p => p.SystemAuditLogs)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK__SystemAud__UserI__0E6E26BF");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.UserId).HasName("PK__Users__1788CC4C0C3D3586");

            entity.HasIndex(e => e.Email, "UQ__Users__A9D10534F1A09631").IsUnique();

            entity.Property(e => e.Address).HasMaxLength(255);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysdatetime())");
            entity.Property(e => e.Email)
                .HasMaxLength(100)
                .IsUnicode(false);
            entity.Property(e => e.FullName).HasMaxLength(100);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.PasswordHash)
                .HasMaxLength(255)
                .IsUnicode(false);
            entity.Property(e => e.Phone)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.Role)
                .HasMaxLength(30)
                .IsUnicode(false)
                .HasDefaultValue("Customer");
            entity.Property(e => e.VipPoints).HasColumnType("decimal(18, 2)");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}