using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MfaAuthenticatorRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "mfa_recovery_authorization_expires_at",
                schema: "auth",
                table: "user_refresh_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "mfa_recovery_authorization_used_at",
                schema: "auth",
                table: "user_refresh_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PendingFailedAttempts",
                schema: "auth",
                table: "user_mfa",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "PendingIsReplacement",
                schema: "auth",
                table: "user_mfa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Movcud gozleyen qeydiyyatlarin cehd limitini yeni ayri saygacda qoruyur.
            migrationBuilder.Sql("""
                UPDATE auth.user_mfa SET "PendingFailedAttempts" = "FailedAttempts"
                WHERE "PendingProtectedSecret" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "mfa_recovery_authorization_expires_at",
                schema: "auth",
                table: "user_refresh_tokens");

            migrationBuilder.DropColumn(
                name: "mfa_recovery_authorization_used_at",
                schema: "auth",
                table: "user_refresh_tokens");

            migrationBuilder.DropColumn(
                name: "PendingFailedAttempts",
                schema: "auth",
                table: "user_mfa");

            migrationBuilder.DropColumn(
                name: "PendingIsReplacement",
                schema: "auth",
                table: "user_mfa");
        }
    }
}
