using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Migrations
{
    /// <inheritdoc />
    public partial class AddBudgetAlertEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EmailAttempts",
                table: "BudgetAlerts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailSentAt",
                table: "BudgetAlerts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextEmailAttemptAt",
                table: "BudgetAlerts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetAlerts_NextEmailAttemptAt",
                table: "BudgetAlerts",
                column: "NextEmailAttemptAt",
                filter: "\"NextEmailAttemptAt\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BudgetAlerts_NextEmailAttemptAt",
                table: "BudgetAlerts");

            migrationBuilder.DropColumn(
                name: "EmailAttempts",
                table: "BudgetAlerts");

            migrationBuilder.DropColumn(
                name: "EmailSentAt",
                table: "BudgetAlerts");

            migrationBuilder.DropColumn(
                name: "NextEmailAttemptAt",
                table: "BudgetAlerts");
        }
    }
}
