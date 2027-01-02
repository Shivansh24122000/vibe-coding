using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobApplications",
                columns: table => new
                {
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobId = table.Column<long>(type: "bigint", nullable: false),
                    CandidateId = table.Column<long>(type: "bigint", nullable: false),
                    ResumeDocumentId = table.Column<long>(type: "bigint", nullable: false),
                    ApplicationNo = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    ProfileSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Source = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    JobRequirementsSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AppliedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    Status = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    SelectedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    JoinedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    ActualJoiningDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobApplications", x => x.ApplicationId);
                    table.CheckConstraint("CK_JobApplications_ApplicationNo_NotBlank", "LEN(LTRIM(RTRIM([ApplicationNo]))) > 0");
                    table.CheckConstraint("CK_JobApplications_JobRequirementsSnapshotJson", "ISJSON([JobRequirementsSnapshotJson]) = 1");
                    table.CheckConstraint("CK_JobApplications_ProfileSnapshotJson", "ISJSON([ProfileSnapshotJson]) = 1");
                    table.CheckConstraint("CK_JobApplications_Source_NotBlank", "LEN(LTRIM(RTRIM([Source]))) > 0");
                    table.CheckConstraint("CK_JobApplications_Status", "[Status] IN ('Applied', 'Screening', 'Shortlisted', 'Interviewing', 'Selected', 'Offered', 'OfferAccepted', 'Joined', 'NotJoined', 'Rejected', 'Withdrawn')");
                    table.ForeignKey(
                        name: "FK_JobApplications_AspNetUsers_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobApplications_AspNetUsers_UpdatedBy",
                        column: x => x.UpdatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobApplications_CandidateDocuments_CandidateId_ResumeDocumentId",
                        columns: x => new { x.CandidateId, x.ResumeDocumentId },
                        principalTable: "CandidateDocuments",
                        principalColumns: new[] { "CandidateId", "DocumentId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobApplications_CandidateProfiles_CandidateId",
                        column: x => x.CandidateId,
                        principalTable: "CandidateProfiles",
                        principalColumn: "CandidateId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobApplications_JobOpenings_JobId",
                        column: x => x.JobId,
                        principalTable: "JobOpenings",
                        principalColumn: "JobId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationNotes",
                columns: table => new
                {
                    NoteId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationNotes", x => x.NoteId);
                    table.CheckConstraint("CK_ApplicationNotes_Body_NotBlank", "LEN(LTRIM(RTRIM([Body]))) > 0");
                    table.ForeignKey(
                        name: "FK_ApplicationNotes_AspNetUsers_AuthorUserId",
                        column: x => x.AuthorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApplicationNotes_JobApplications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "JobApplications",
                        principalColumn: "ApplicationId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationStatusHistory",
                columns: table => new
                {
                    HistoryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    FromStatus = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    ToStatus = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationStatusHistory", x => x.HistoryId);
                    table.CheckConstraint("CK_ApplicationStatusHistory_FromStatus", "[FromStatus] IS NULL OR [FromStatus] IN ('Applied', 'Screening', 'Shortlisted', 'Interviewing', 'Selected', 'Offered', 'OfferAccepted', 'Joined', 'NotJoined', 'Rejected', 'Withdrawn')");
                    table.CheckConstraint("CK_ApplicationStatusHistory_ToStatus", "[ToStatus] IN ('Applied', 'Screening', 'Shortlisted', 'Interviewing', 'Selected', 'Offered', 'OfferAccepted', 'Joined', 'NotJoined', 'Rejected', 'Withdrawn')");
                    table.ForeignKey(
                        name: "FK_ApplicationStatusHistory_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApplicationStatusHistory_JobApplications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "JobApplications",
                        principalColumn: "ApplicationId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationNotes_Application",
                table: "ApplicationNotes",
                columns: new[] { "ApplicationId", "CreatedAtUtc", "NoteId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationNotes_AuthorUserId",
                table: "ApplicationNotes",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationStatusHistory_ActorUserId",
                table: "ApplicationStatusHistory",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationStatusHistory_Application",
                table: "ApplicationStatusHistory",
                columns: new[] { "ApplicationId", "OccurredAtUtc", "HistoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Applications_Candidate_Applied",
                table: "JobApplications",
                columns: new[] { "CandidateId", "AppliedAtUtc", "ApplicationId" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_Applications_Job_Status_Applied",
                table: "JobApplications",
                columns: new[] { "JobId", "Status", "AppliedAtUtc", "ApplicationId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_ApplicationNo",
                table: "JobApplications",
                column: "ApplicationNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_CandidateId_ResumeDocumentId",
                table: "JobApplications",
                columns: new[] { "CandidateId", "ResumeDocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_CreatedBy",
                table: "JobApplications",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_UpdatedBy",
                table: "JobApplications",
                column: "UpdatedBy");

            migrationBuilder.CreateIndex(
                name: "UQ_JobApplications_JobCandidate",
                table: "JobApplications",
                columns: new[] { "JobId", "CandidateId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationNotes");

            migrationBuilder.DropTable(
                name: "ApplicationStatusHistory");

            migrationBuilder.DropTable(
                name: "JobApplications");
        }
    }
}
