using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace redis_visitor_analytics.persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyStat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    PageViews = table.Column<decimal>(type: "numeric", nullable: false),
                    UniqueVisitors = table.Column<decimal>(type: "numeric", nullable: false),
                    PeakOnline = table.Column<decimal>(type: "numeric", nullable: false),
                    TopPagesJson = table.Column<string>(type: "text", nullable: true),
                    CreatedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModifiedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyStat", x => x.Id);
                    table.CheckConstraint("CK_DailyStat_PageViews", "\"PageViews\" >= 0");
                    table.CheckConstraint("CK_DailyStat_PeakOnline", "\"PeakOnline\" >= 0");
                    table.CheckConstraint("CK_DailyStat_UniqueVisitors", "\"UniqueVisitors\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "OnlineSnapshot",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OnlineCount = table.Column<decimal>(type: "numeric", nullable: false),
                    CreatedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModifiedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnlineSnapshot", x => x.Id);
                    table.CheckConstraint("CK_OnlineSnapshot_OnlineCount", "\"OnlineCount\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Page",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Path = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModifiedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Page", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PageDailyStat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    PageId = table.Column<Guid>(type: "uuid", nullable: false),
                    Views = table.Column<decimal>(type: "numeric", nullable: false),
                    CreatedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModifiedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PageDailyStat", x => x.Id);
                    table.CheckConstraint("CK_PageDailyStat_Views", "\"Views\" >= 0");
                    table.ForeignKey(
                        name: "FK_PageDailyStat_Page",
                        column: x => x.PageId,
                        principalTable: "Page",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PageViewEvent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PageId = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitorId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ViewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModifiedOnUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PageViewEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PageViewEvent_Page",
                        column: x => x.PageId,
                        principalTable: "Page",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_DailyStat_Date",
                table: "DailyStat",
                column: "Date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OnlineSnapshot_CapturedAtUtc",
                table: "OnlineSnapshot",
                column: "CapturedAtUtc");

            migrationBuilder.CreateIndex(
                name: "UX_Page_Path",
                table: "Page",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PageDailyStat_PageId",
                table: "PageDailyStat",
                column: "PageId");

            migrationBuilder.CreateIndex(
                name: "UX_PageDailyStat_Date_PageId",
                table: "PageDailyStat",
                columns: new[] { "Date", "PageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PageViewEvent_PageId_ViewedAtUtc",
                table: "PageViewEvent",
                columns: new[] { "PageId", "ViewedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PageViewEvent_ViewedAtUtc",
                table: "PageViewEvent",
                column: "ViewedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyStat");

            migrationBuilder.DropTable(
                name: "OnlineSnapshot");

            migrationBuilder.DropTable(
                name: "PageDailyStat");

            migrationBuilder.DropTable(
                name: "PageViewEvent");

            migrationBuilder.DropTable(
                name: "Page");
        }
    }
}
