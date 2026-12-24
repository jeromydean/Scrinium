using System.Net;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Storage.S3;

/// <summary>Stores blobs in one bucket of an S3-compatible store.</summary>
/// <remarks>
/// Retries and timeouts are the SDK's (<see cref="S3StorageServiceCollectionExtensions.CreateConfig"/>). Every write
/// goes to a key the caller chose, so repeating it is safe, and the SDK rewinds the stream before each attempt.
/// </remarks>
public sealed class S3StorageService : IStorageService
{
  // S3's own limit, in UTF-8 bytes.
  private const int MaxKeyBytes = 1024;
  private const string NoSuchKey = "NoSuchKey";

  private readonly IAmazonS3 _s3;
  private readonly string _bucketName;

  /// <summary>Creates the service.</summary>
  /// <param name="s3">The S3 client.</param>
  /// <param name="bucketName">The bucket; it must exist.</param>
  /// <exception cref="ArgumentNullException"><paramref name="s3"/> or <paramref name="bucketName"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="bucketName"/> is blank.</exception>
  public S3StorageService(IAmazonS3 s3, string bucketName)
  {
    ArgumentNullException.ThrowIfNull(s3);
    ArgumentException.ThrowIfNullOrWhiteSpace(bucketName);
    _s3 = s3;
    _bucketName = bucketName;
  }

  /// <inheritdoc />
  public async Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default)
  {
    CheckKey(blobKey);
    ArgumentNullException.ThrowIfNull(stream);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
    if (!stream.CanSeek)
    {
      throw new ArgumentException("The stream must be seekable.", nameof(stream));
    }

    PutObjectRequest request = new()
    {
      BucketName = _bucketName,
      Key = blobKey,
      InputStream = stream,
      ContentType = contentType,
      AutoCloseStream = false,
      AutoResetStreamPosition = true,
      // One signed payload: several S3-compatible stores reject the aws-chunked encoding.
      UseChunkEncoding = false,
    };
    await CallAsync("PutObject", blobKey, () => _s3.PutObjectAsync(request, ct), ct);
  }

  /// <inheritdoc />
  public async Task<StoredBlob?> OpenBlobAsync(string blobKey, CancellationToken ct = default)
  {
    CheckKey(blobKey);

    GetObjectResponse? response = await CallAsync("GetObject", blobKey, () => GetOrNullAsync(blobKey, ct), ct);
    if (response is null)
    {
      return null;
    }

    try
    {
      return new StoredBlob(new ResponseOwningStream(response.ResponseStream, response), response.Headers.ContentType, response.ContentLength);
    }
    catch
    {
      // Nothing took ownership of the response; release the connection before rethrowing.
      response.Dispose();
      throw;
    }
  }

  /// <inheritdoc />
  public async Task DeleteBlobAsync(string blobKey, CancellationToken ct = default)
  {
    CheckKey(blobKey);

    await CallAsync("DeleteObject", blobKey, () => _s3.DeleteObjectAsync(_bucketName, blobKey, ct), ct);
  }

  // Only a missing key is "no blob": a missing bucket is also a 404, but it is a broken setup and must fail.
  private async Task<GetObjectResponse?> GetOrNullAsync(string blobKey, CancellationToken ct)
  {
    try
    {
      return await _s3.GetObjectAsync(_bucketName, blobKey, ct);
    }
    catch (AmazonS3Exception ex) when (ex is NoSuchKeyException || ex.ErrorCode == NoSuchKey)
    {
      return null;
    }
  }

  // Keeps SDK exceptions from leaking past this class: every failure is an HttpRequestException, except a
  // cancellation the caller asked for.
  private async Task<T> CallAsync<T>(string operation, string blobKey, Func<Task<T>> call, CancellationToken ct)
  {
    try
    {
      return await call();
    }
    catch (AmazonServiceException ex)
    {
      HttpStatusCode? status = ex.StatusCode == default ? null : ex.StatusCode;
      string reason = status is null ? ex.Message : $"{ex.ErrorCode} ({(int)status}).";
      throw new HttpRequestException(FailureMessage(operation, blobKey, reason), ex, status);
    }
    catch (Exception ex) when (IsNoAnswer(ex) && !ct.IsCancellationRequested)
    {
      throw new HttpRequestException(FailureMessage(operation, blobKey, ex.Message), ex);
    }
  }

  // The SDK wraps some network failures and lets others through as they are; its own timeout is a cancellation.
  private static bool IsNoAnswer(Exception exception) =>
    exception is AmazonClientException or HttpRequestException or IOException or TimeoutException or OperationCanceledException;

  private string FailureMessage(string operation, string blobKey, string reason) =>
    $"S3 {operation} of '{blobKey}' in bucket '{_bucketName}' failed: {reason}";

  private static void CheckKey(string blobKey)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(blobKey);
    if (Encoding.UTF8.GetByteCount(blobKey) > MaxKeyBytes)
    {
      throw new ArgumentException("The key is longer than 1024 UTF-8 bytes.", nameof(blobKey));
    }
  }
}