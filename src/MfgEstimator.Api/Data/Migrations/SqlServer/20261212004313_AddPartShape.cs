using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MfgEstimator.Api.Data.Migrations.SqlServer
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
                type: "nvarchar(400)",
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
