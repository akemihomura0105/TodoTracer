using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TodoTracer.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropPinnedTimerTodos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PinnedTimerTodos");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PinnedTimerTodos",
                columns: table => new
                {
                    TodoId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PinnedTimerTodos", x => x.TodoId);
                    table.ForeignKey(
                        name: "FK_PinnedTimerTodos_Todos_TodoId",
                        column: x => x.TodoId,
                        principalTable: "Todos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PinnedTimerTodos_Order",
                table: "PinnedTimerTodos",
                column: "Order");
        }
    }
}
