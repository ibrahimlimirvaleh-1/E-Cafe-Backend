using System.Net;
using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Services.MinIO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class BufferedStorageDownloadTests
{
    [Theory]
    [InlineData(4, true, 1)]
    [InlineData(32 * 1024 * 1024 + 1, false, 0)]
    [InlineData(3, false, 1)]
    [InlineData(5, false, 1)]
    public async Task DownloadReturnsExactObjectOrRejectsInvalidSizeWithoutUnboundedRead(
        int declaredSize, bool accepted, int expectedBodyReads)
    {
        byte[] payload = [1, 2, 3, 4];
        var objectReads = 0;
        var token = Guid.NewGuid().ToString("D");
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var storage = builder.Build();
        storage.Run(async context =>
        {
            context.Response.Headers["x-amz-bucket-region"] = "us-east-1";
            if (context.Request.Query.ContainsKey("location"))
            {
                context.Response.ContentType = "application/xml";
                await context.Response.WriteAsync("<LocationConstraint xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">us-east-1</LocationConstraint>");
                return;
            }
            if (context.Request.Path.Equals(new PathString("/audit-files")) || context.Request.Path.Equals(new PathString("/audit-files/")))
                return;
            if (!context.Request.Path.Equals(new PathString($"/audit-files/{token}")))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            context.Response.ContentType = "image/png";
            context.Response.Headers.ETag = "\"synthetic\"";
            context.Response.Headers.LastModified = "Thu, 01 Jan 2026 00:00:00 GMT";
            if (HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.ContentLength = declaredSize;
                return;
            }

            Interlocked.Increment(ref objectReads);
            context.Response.ContentLength = payload.Length;
            await context.Response.Body.WriteAsync(payload, context.RequestAborted);
        });
        await storage.StartAsync();

        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Minio:Endpoint"] = new Uri(storage.Urls.Single()).Authority,
            ["Minio:BucketName"] = "audit-files",
            ["Minio:AccessKey"] = "synthetic-audit",
            ["Minio:SecretKey"] = "synthetic-test-only-key"
        }).Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var files = new MinioManager(new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = timeout.Token } },
            Mock.Of<IMapper>(), settings, NullLogger<MinioManager>.Instance);

        if (accepted)
        {
            var response = await files.GetFileAsync(token);
            Assert.Equal(payload, response.Bytes);
            Assert.Equal("image/png", response.ContentType);
        }
        else
        {
            var exception = await Assert.ThrowsAsync<ServiceUnavailableException>(() => files.GetFileAsync(token));
            Assert.Equal(ErrorCode.FileStorageUnavailable, exception.Code);
        }
        Assert.Equal(expectedBodyReads, objectReads);
    }
}
