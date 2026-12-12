using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MfgEstimator.Api.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class AddPartShape : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ShapeClass",
                table: "Parts",
                type: "TEXT",
                maxLength: 400,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ShapeClass",
                table: "Parts");
        }
    }
}
