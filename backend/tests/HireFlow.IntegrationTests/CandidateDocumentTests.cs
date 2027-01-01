using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Application.Candidates;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Candidates;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class CandidateDocumentTests(SqlServerFixture sql)
{
    private const string DocumentsPath = "/api/v1/candidates/me/documents";

    private static readonly byte[] PdfV1 =
        Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Title (Synthetic Resume v1) >>\nendobj\n%%EOF\n");

    private static readonly byte[] PdfV2 =
        Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Title (Synthetic Resume v2) >>\nendobj\n%%EOF\n");

    [Fact]
    public async Task Candidate_documents_are_private_versioned_and_download_only_ready_owned_files()
    {
        using var client = sql.Factory.CreateClient();
        var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);
        var other = await CreateAndSignInAsync(client, AppRoles.Candidate);
        var recruiter = await CreateAndSignInAsync(client, AppRoles.Recruiter);
        var admin = await CreateAndSignInAsync(client, AppRoles.Admin);

        using (var anonymous = await client.GetAsync(DocumentsPath))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var staffList = await SendAsync(client, HttpMethod.Get, DocumentsPath, recruiter.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, staffList.StatusCode);
        }

        CandidateDocumentView first;
        using (var uploadV1 = await UploadAsync(client, owner.Token, PdfV1, "../../evil/resume.pdf"))
        {
            Assert.Equal(HttpStatusCode.Created, uploadV1.StatusCode);
            Assert.StartsWith("/api/v1/documents/", uploadV1.Headers.Location!.OriginalString);
            Assert.EndsWith("/download", uploadV1.Headers.Location!.OriginalString);
            first = (await uploadV1.Content.ReadFromJsonAsync<CandidateDocumentView>())!;
            Assert.Equal($"/api/v1/documents/{first.DocumentId}/download", uploadV1.Headers.Location!.OriginalString);
            Assert.Equal(1, first.VersionNo);
            Assert.Equal("resume.pdf", first.OriginalName);
            Assert.Equal("application/pdf", first.ContentType);
            Assert.Equal(PdfV1.LongLength, first.ByteSize);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(PdfV1)).ToLowerInvariant(), first.Sha256);
            Assert.Equal("Ready", first.ScanStatus);
            Assert.True(first.DocumentId > 0);
        }

        string firstObjectKey;
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var stored = await database.CandidateDocuments.AsNoTracking().SingleAsync(item => item.DocumentId == first.DocumentId);
            firstObjectKey = stored.ObjectKey;
            Assert.Matches("^[0-9a-f]{32}$", firstObjectKey);
            Assert.Equal(CandidateDocumentScanStatuses.Ready, stored.ScanStatus);
            Assert.True(File.Exists(ObjectPath(firstObjectKey)));
        }

        CandidateDocumentView second;
        using (var uploadV2 = await UploadAsync(client, owner.Token, PdfV2, "resume-v2.pdf"))
        {
            Assert.Equal(HttpStatusCode.Created, uploadV2.StatusCode);
            second = (await uploadV2.Content.ReadFromJsonAsync<CandidateDocumentView>())!;
            Assert.Equal(2, second.VersionNo);
        }

        using (var listResponse = await SendAsync(client, HttpMethod.Get, DocumentsPath, owner.Token))
        {
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var documents = (await listResponse.Content.ReadFromJsonAsync<CandidateDocumentView[]>())!;
            Assert.Equal([2, 1], documents.Select(item => item.VersionNo).ToArray());
            Assert.Equal(second.DocumentId, documents[0].DocumentId);
            Assert.Equal(first.DocumentId, documents[1].DocumentId);
            Assert.Equal(first.Sha256, documents[1].Sha256);
        }

        // A second ready version does not mutate version 1, and both download as attachments.
        using (var downloadV1 = await SendAsync(client, HttpMethod.Get, $"/api/v1/documents/{first.DocumentId}/download", owner.Token))
        {
            Assert.Equal(HttpStatusCode.OK, downloadV1.StatusCode);
            Assert.Equal("application/pdf", downloadV1.Content.Headers.ContentType!.MediaType);
            Assert.Equal("attachment", downloadV1.Content.Headers.ContentDisposition!.DispositionType);
            Assert.Contains("resume.pdf", downloadV1.Content.Headers.ContentDisposition.FileNameStar?.ToString()
                ?? downloadV1.Content.Headers.ContentDisposition.FileName?.ToString());
            Assert.Equal(PdfV1, await downloadV1.Content.ReadAsByteArrayAsync());
        }

        using (var downloadV2 = await SendAsync(client, HttpMethod.Get, $"/api/v1/documents/{second.DocumentId}/download", owner.Token))
        {
            Assert.Equal(HttpStatusCode.OK, downloadV2.StatusCode);
            Assert.Equal(PdfV2, await downloadV2.Content.ReadAsByteArrayAsync());
        }

        // TC-06: another candidate cannot see metadata or download, and staff without an assigned
        // application context receive a concealed 404; Admin lacks the document permission (403).
        using (var otherList = await SendAsync(client, HttpMethod.Get, DocumentsPath, other.Token))
        {
            Assert.Equal(HttpStatusCode.OK, otherList.StatusCode);
            Assert.Empty((await otherList.Content.ReadFromJsonAsync<CandidateDocumentView[]>())!);
        }

        using (var otherDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{first.DocumentId}/download", other.Token))
        {
            await AssertProblemAsync(otherDownload, HttpStatusCode.NotFound, "DOCUMENT_NOT_FOUND");
        }

        using (var recruiterDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{first.DocumentId}/download", recruiter.Token))
        {
            await AssertProblemAsync(recruiterDownload, HttpStatusCode.NotFound, "DOCUMENT_NOT_FOUND");
        }

        using (var adminDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{first.DocumentId}/download", admin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, adminDownload.StatusCode);
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var storedFirst = await database.CandidateDocuments.AsNoTracking().SingleAsync(item => item.DocumentId == first.DocumentId);
            Assert.Equal(firstObjectKey, storedFirst.ObjectKey);
            Assert.Equal(CandidateDocumentScanStatuses.Ready, storedFirst.ScanStatus);
            Assert.Equal(first.Sha256, Convert.ToHexString(storedFirst.Sha256).ToLowerInvariant());
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "CandidateDocument"
                && log.ObjectId == first.DocumentId.ToString() && log.Action == "CandidateDocumentReady"));
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "CandidateDocument"
                && log.ObjectId == first.DocumentId.ToString() && log.Action == "CandidateDocumentDownloaded"));
        }
    }

    [Fact]
    public async Task Upload_rejects_oversized_disguised_and_wrong_type_files()
    {
        using var client = sql.Factory.CreateClient();
        var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);

        var oversized = new byte[CandidateProfileRules.MaxDocumentBytes + 1];
        Encoding.ASCII.GetBytes("%PDF-1.7\n").CopyTo(oversized, 0);
        using (var response = await UploadAsync(client, owner.Token, oversized, "too-big.pdf"))
        {
            await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "CANDIDATE_DOCUMENT_TOO_LARGE");
        }

        using (var response = await UploadAsync(client, owner.Token, "MZ\u0090\u0000\u0003fake executable"u8.ToArray(),
            "resume.pdf", "application/pdf"))
        {
            await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        using (var response = await UploadAsync(client, owner.Token, PdfV1, "resume.pdf", "application/octet-stream"))
        {
            await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        using (var request = new HttpRequestMessage(HttpMethod.Post, DocumentsPath))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner.Token);
            request.Content = JsonContent.Create(new { file = "not multipart" });
            using var response = await client.SendAsync(request);
            await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        using (var empty = await UploadAsync(client, owner.Token, [], "empty.pdf"))
        {
            await AssertProblemAsync(empty, HttpStatusCode.UnsupportedMediaType, "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        using (var list = await SendAsync(client, HttpMethod.Get, DocumentsPath, owner.Token))
        {
            Assert.Empty((await list.Content.ReadFromJsonAsync<CandidateDocumentView[]>())!);
        }
    }

    [Fact]
    public async Task Unavailable_scanner_quarantines_uploads_fail_closed()
    {
        var scanner = new FixedFileScanner(FileScanVerdict.Unavailable);
        using var factory = CreateFactoryWith(services =>
        {
            services.RemoveAll<IFileScanner>();
            services.AddSingleton<IFileScanner>(scanner);
        });
        using var client = factory.CreateClient();
        var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);

        CandidateDocumentView uploaded;
        using (var response = await UploadAsync(client, owner.Token, PdfV1, "resume.pdf"))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            uploaded = (await response.Content.ReadFromJsonAsync<CandidateDocumentView>())!;
            Assert.Equal("Quarantined", uploaded.ScanStatus);
            Assert.Equal(1, uploaded.VersionNo);
        }

        Assert.Equal(1, scanner.Calls);
        string objectKey;
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var stored = await database.CandidateDocuments.AsNoTracking().SingleAsync(item => item.DocumentId == uploaded.DocumentId);
            Assert.Equal(CandidateDocumentScanStatuses.Quarantined, stored.ScanStatus);
            objectKey = stored.ObjectKey;
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "CandidateDocument"
                && log.ObjectId == uploaded.DocumentId.ToString() && log.Action == "CandidateDocumentScanUnavailable"
                && log.ReasonCode == "SCANNER_UNAVAILABLE"));
        }

        Assert.True(File.Exists(ObjectPath(objectKey)));
        using (var download = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{uploaded.DocumentId}/download", owner.Token))
        {
            await AssertProblemAsync(download, HttpStatusCode.NotFound, "DOCUMENT_NOT_READY");
        }

        using (var list = await SendAsync(client, HttpMethod.Get, DocumentsPath, owner.Token))
        {
            var documents = (await list.Content.ReadFromJsonAsync<CandidateDocumentView[]>())!;
            Assert.Equal("Quarantined", Assert.Single(documents).ScanStatus);
        }
    }

    [Fact]
    public async Task Infected_scan_rejects_and_removes_object_and_scanner_failure_quarantines()
    {
        using (var infectedFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IFileScanner>();
                   services.AddSingleton<IFileScanner>(new FixedFileScanner(FileScanVerdict.Infected));
               }))
        using (var client = infectedFactory.CreateClient())
        {
            var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);
            CandidateDocumentView rejected;
            using (var response = await UploadAsync(client, owner.Token, PdfV1, "resume.pdf"))
            {
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                rejected = (await response.Content.ReadFromJsonAsync<CandidateDocumentView>())!;
                Assert.Equal("Rejected", rejected.ScanStatus);
            }

            using (var scope = sql.CreateScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
                var stored = await database.CandidateDocuments.AsNoTracking().SingleAsync(item => item.DocumentId == rejected.DocumentId);
                Assert.Equal(CandidateDocumentScanStatuses.Rejected, stored.ScanStatus);
                Assert.False(File.Exists(ObjectPath(stored.ObjectKey)));
                Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "CandidateDocument"
                    && log.ObjectId == rejected.DocumentId.ToString() && log.Action == "CandidateDocumentRejected"));
            }

            using (var download = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/documents/{rejected.DocumentId}/download", owner.Token))
            {
                await AssertProblemAsync(download, HttpStatusCode.NotFound, "DOCUMENT_NOT_READY");
            }
        }

        using (var throwingFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IFileScanner>();
                   services.AddSingleton<IFileScanner>(new ThrowingFileScanner());
               }))
        using (var client = throwingFactory.CreateClient())
        {
            var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);
            using var response = await UploadAsync(client, owner.Token, PdfV1, "resume.pdf");
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var uploaded = (await response.Content.ReadFromJsonAsync<CandidateDocumentView>())!;
            Assert.Equal("Quarantined", uploaded.ScanStatus);
        }
    }

    [Fact]
    public async Task Orphan_object_is_removed_when_persistence_fails_and_storage_failure_creates_no_metadata()
    {
        var storage = new InMemoryFileStorage();
        var throwingAudit = new ThrowingAuditLogWriter();
        using (var failingPersistenceFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IFileStorage>();
                   services.AddSingleton<IFileStorage>(storage);
                   services.RemoveAll<IAuditLogWriter>();
                   services.AddScoped<IAuditLogWriter>(_ => throwingAudit);
               }))
        using (var client = failingPersistenceFactory.CreateClient())
        {
            var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);
            using var response = await UploadAsync(client, owner.Token, PdfV1, "resume.pdf");
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(1, storage.SaveCalls);
            Assert.Equal(1, storage.DeleteCalls);
            Assert.Empty(storage.Objects);

            using var scope = sql.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.False(await database.CandidateDocuments.AnyAsync(item => item.CandidateId == owner.CandidateId));
        }

        var failingStorage = new InMemoryFileStorage { ThrowOnSave = true };
        using (var storageFailureFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IFileStorage>();
                   services.AddSingleton<IFileStorage>(failingStorage);
               }))
        using (var client = storageFailureFactory.CreateClient())
        {
            var owner = await CreateAndSignInAsync(client, AppRoles.Candidate);
            using var response = await UploadAsync(client, owner.Token, PdfV1, "resume.pdf");
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(1, failingStorage.SaveCalls);
            Assert.Empty(failingStorage.Objects);

            using var scope = sql.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.False(await database.CandidateDocuments.AnyAsync(item => item.CandidateId == owner.CandidateId));
        }
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateFactoryWith(
        Action<IServiceCollection> configureServices) =>
        sql.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => configureServices(services)));

    private string ObjectPath(string objectKey) =>
        Path.Combine(sql.Factory.StorageRoot, objectKey[..2], objectKey);

    private async Task<(string Token, long CandidateId)> CreateAndSignInAsync(HttpClient client, string role)
    {
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var email = $"doc-{Guid.NewGuid():N}@example.test";
        const string password = "candidate document test passphrase";
        var user = new HireFlowUser { Id = Guid.NewGuid(), Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        long candidateId = 0;
        if (role == AppRoles.Candidate)
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var profile = new CandidateProfile { UserId = user.Id, FullName = "Synthetic Candidate" };
            database.Add(profile);
            await database.SaveChangesAsync();
            candidateId = profile.CandidateId;
        }

        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        return (token, candidateId);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client, string token, byte[] bytes, string fileName, string contentType = "application/pdf")
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", fileName);
        using var request = new HttpRequestMessage(HttpMethod.Post, DocumentsPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = form;
        return await client.SendAsync(request);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
    }

    private sealed class FixedFileScanner(FileScanVerdict verdict) : IFileScanner
    {
        public int Calls { get; private set; }

        public async Task<FileScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken = default)
        {
            Calls++;
            await content.CopyToAsync(Stream.Null, cancellationToken);
            return verdict;
        }
    }

    private sealed class ThrowingFileScanner : IFileScanner
    {
        public Task<FileScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken = default) =>
            throw new IOException("Scanner transport unavailable.");
    }

    private sealed class ThrowingAuditLogWriter : IAuditLogWriter
    {
        public Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated audit persistence failure.");
    }

    private sealed class InMemoryFileStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

        public int SaveCalls { get; private set; }

        public int DeleteCalls { get; private set; }

        public bool ThrowOnSave { get; init; }

        public async Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            if (ThrowOnSave)
            {
                throw new IOException("Simulated storage write failure.");
            }

            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            Objects[key] = buffer.ToArray();
            return key;
        }

        public Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken = default)
        {
            if (!Objects.TryGetValue(objectKey, out var bytes))
            {
                throw new FileNotFoundException("Object not found.");
            }

            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }

        public Task DeleteIfExistsAsync(string objectKey, CancellationToken cancellationToken = default)
        {
            DeleteCalls++;
            Objects.Remove(objectKey);
            return Task.CompletedTask;
        }
    }
}
