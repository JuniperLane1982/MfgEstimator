using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MfgEstimator.Api.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class AddPartGeometry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "BoundingXIn",
                table: "Parts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BoundingYIn",
                table: "Parts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BoundingZIn",
                table: "Parts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GeometryEngine",
                table: "Parts",
                type: "TEXT",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinInternalRadiusIn",
                table: "Parts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SetupDirections",
                table: "Parts",
                type: "TEXT",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "StockRemovalIn3",
                table: "Parts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "VolumeIn3",
                table: "Parts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Direction",
                table: "Features",
                type: "TEXT",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Through",
                table: "Features",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BoundingXIn",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "BoundingYIn",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "BoundingZIn",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "GeometryEngine",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "MinInternalRadiusIn",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "SetupDirections",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "StockRemovalIn3",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "VolumeIn3",
                table: "Parts");

            migrationBuilder.DropColumn(
                name: "Direction",
                table: "Features");

            migrationBuilder.DropColumn(
                name: "Through",
                table: "Features");
        }
    }
}
