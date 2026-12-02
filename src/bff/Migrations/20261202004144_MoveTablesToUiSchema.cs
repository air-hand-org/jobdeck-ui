using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ui.Bff.Migrations;

/// <inheritdoc />
public partial class _20261202004144_MoveTablesToUiSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ui");

        migrationBuilder.RenameTable(
            name: "Sessions",
            schema: "public",
            newSchema: "ui");

        migrationBuilder.RenameTable(
            name: "Profiles",
            schema: "public",
            newSchema: "ui");

        migrationBuilder.RenameTable(
            name: "OpenIddictTokens",
            schema: "public",
            newSchema: "ui");

        migrationBuilder.RenameTable(
            name: "OpenIddictScopes",
            schema: "public",
            newSchema: "ui");

        migrationBuilder.RenameTable(
            name: "OpenIddictAuthorizations",
            schema: "public",
            newSchema: "ui");

        migrationBuilder.RenameTable(
            name: "OpenIddictApplications",
            schema: "public",
            newSchema: "ui");

        migrationBuilder.RenameTable(
            name: "DataProtectionKeys",
            schema: "public",
            newSchema: "ui");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(
            name: "Sessions",
            schema: "ui",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "Profiles",
            schema: "ui",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "OpenIddictTokens",
            schema: "ui",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "OpenIddictScopes",
            schema: "ui",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "OpenIddictAuthorizations",
            schema: "ui",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "OpenIddictApplications",
            schema: "ui",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "DataProtectionKeys",
            schema: "ui",
            newSchema: "public");
    }
}
