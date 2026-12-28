using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace HireFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthorizationCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    PermissionId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.PermissionId);
                });

            migrationBuilder.CreateTable(
                name: "RolePermissions",
                columns: table => new
                {
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PermissionId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermissions", x => new { x.RoleId, x.PermissionId });
                    table.ForeignKey(
                        name: "FK_RolePermissions_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RolePermissions_Permissions_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "Permissions",
                        principalColumn: "PermissionId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "AspNetRoles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[,]
                {
                    { new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04"), "b1a2c3d4-0004-4000-8000-000000000004", "Manager", "MANAGER" },
                    { new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02"), "b1a2c3d4-0002-4000-8000-000000000002", "HR Head", "HR HEAD" },
                    { new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01"), "b1a2c3d4-0001-4000-8000-000000000001", "Admin", "ADMIN" },
                    { new Guid("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05"), "b1a2c3d4-0005-4000-8000-000000000005", "Interviewer", "INTERVIEWER" },
                    { new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03"), "b1a2c3d4-0003-4000-8000-000000000003", "Recruiter", "RECRUITER" }
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "PermissionId", "Code", "Description", "IsActive" },
                values: new object[,]
                {
                    { 1, "Users.Read", "Read internal user accounts.", true },
                    { 2, "Users.Manage", "Create, update, activate and deactivate internal user accounts.", true },
                    { 3, "Roles.Manage", "View the permission catalog and manage role-permission mappings.", true },
                    { 4, "Masters.Read", "Read master data values.", true },
                    { 5, "Masters.Manage", "Create and update master data values.", true },
                    { 6, "Requisition.Read", "Read hiring requisitions within assigned scope.", true },
                    { 7, "Requisition.Create", "Create and submit department hiring requisitions.", true },
                    { 8, "Requisition.Approve", "Approve, return or reject hiring requisitions.", true },
                    { 9, "Job.Read", "Read job openings within assigned scope.", true },
                    { 10, "Job.Manage", "Create, publish, hold, resume, close and cancel assigned jobs.", true },
                    { 11, "Application.Apply", "Apply for published jobs and manage own applications.", true },
                    { 12, "Application.Read", "Read applications within assigned scope.", true },
                    { 13, "Application.Screen", "Screen, shortlist and reject applications for assigned jobs.", true },
                    { 14, "Application.Select", "Select a candidate for a department.", true },
                    { 15, "Interview.Schedule", "Schedule and manage interviews for assigned applications.", true },
                    { 16, "Interview.Confirm", "Confirm attendance for own scheduled interview.", true },
                    { 17, "Interview.Evaluate", "Submit evaluations for assigned interview panel.", true },
                    { 18, "Offer.Prepare", "Prepare and release offers for assigned applications.", true },
                    { 19, "Offer.CompensationRead", "Read offer compensation within authorized scope.", true },
                    { 20, "Offer.Approve", "Approve, return or reject offers.", true },
                    { 21, "Offer.Accept", "Accept or decline own released offer.", true },
                    { 22, "CandidateDocument.Read", "Download candidate documents within authorized scope.", true },
                    { 23, "Report.Read", "Read recruitment reports within authorized scope.", true },
                    { 24, "Audit.Read", "Read audit logs within authorized scope.", true }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                values: new object[,]
                {
                    { 11, new Guid("1f3bfc63-9199-4258-a2d0-43aa735cba37") },
                    { 16, new Guid("1f3bfc63-9199-4258-a2d0-43aa735cba37") },
                    { 21, new Guid("1f3bfc63-9199-4258-a2d0-43aa735cba37") },
                    { 22, new Guid("1f3bfc63-9199-4258-a2d0-43aa735cba37") },
                    { 1, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 4, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 6, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 7, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 9, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 12, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 14, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 17, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 22, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 23, new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04") },
                    { 1, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 4, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 6, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 8, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 9, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 12, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 19, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 20, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 23, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 24, new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02") },
                    { 1, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 2, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 3, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 4, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 5, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 23, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 24, new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01") },
                    { 12, new Guid("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05") },
                    { 17, new Guid("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05") },
                    { 22, new Guid("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05") },
                    { 23, new Guid("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05") },
                    { 1, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 4, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 6, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 9, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 10, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 12, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 13, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 15, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 17, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 18, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 19, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 22, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") },
                    { 23, new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03") }
                });

            migrationBuilder.CreateIndex(
                name: "UQ_Permissions_Code",
                table: "Permissions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_PermissionId",
                table: "RolePermissions",
                column: "PermissionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RolePermissions");

            migrationBuilder.DropTable(
                name: "Permissions");

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03"));
        }
    }
}
