using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TodoTracer.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class TagNavSidebarOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "NavSidebarOrder",
                table: "Tags",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            // Kind = 0 即 TagKind.Custom；按原字母序赋初值，与升级前侧栏展示一致。
            migrationBuilder.Sql(
                """
                WITH ord AS (
                    SELECT Id AS TagId,
                           ROW_NUMBER() OVER (
                               ORDER BY DisplayName COLLATE NOCASE ASC, CAST(Id AS TEXT) ASC) AS rn
                    FROM Tags
                    WHERE Kind = 0
                )
                UPDATE Tags
                SET NavSidebarOrder = COALESCE((SELECT rn * 1024.0 FROM ord WHERE ord.TagId = Tags.Id), Tags.NavSidebarOrder)
                WHERE Tags.Kind = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NavSidebarOrder",
                table: "Tags");
        }
    }
}
