using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolElections.Migrations
{
    /// <inheritdoc />
    public partial class InitialSUE : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "SUE");

            migrationBuilder.CreateTable(
                name: "Candidate",
                schema: "SUE",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    PhaseId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsWinner = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Candidate", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Election",
                schema: "SUE",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SchoolStage = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    SchoolRound = table.Column<int>(type: "int", nullable: true),
                    SchoolDeadline = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SchoolStageUpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SchoolAnnounced = table.Column<bool>(type: "bit", nullable: true),
                    SchoolAnnouncedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Election", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Phase",
                schema: "SUE",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ElectionId = table.Column<long>(type: "bigint", nullable: true),
                    ClassId = table.Column<long>(type: "bigint", nullable: true),
                    CommitteeId = table.Column<long>(type: "bigint", nullable: true),
                    StatusId = table.Column<long>(type: "bigint", nullable: true),
                    RoundNo = table.Column<int>(type: "int", nullable: true),
                    NominationDeadline = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VotingDeadline = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VotingEndedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Phase", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Vote",
                schema: "SUE",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VoterId = table.Column<long>(type: "bigint", nullable: true),
                    CandidateId = table.Column<long>(type: "bigint", nullable: true),
                    PhaseId = table.Column<long>(type: "bigint", nullable: true),
                    ClassId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vote", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Candidate",
                schema: "SUE");

            migrationBuilder.DropTable(
                name: "Election",
                schema: "SUE");

            migrationBuilder.DropTable(
                name: "Phase",
                schema: "SUE");

            migrationBuilder.DropTable(
                name: "Vote",
                schema: "SUE");
        }
    }
}
