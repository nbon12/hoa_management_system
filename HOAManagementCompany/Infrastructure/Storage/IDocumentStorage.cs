namespace HOAManagementCompany.Infrastructure.Storage;

public interface IDocumentStorage
{
    Task<string> GetPreSignedUrlAsync(string storageKey, CancellationToken ct = default);
    /// <summary>True when an object exists at <paramref name="storageKey"/> (027: attachment unavailable state).</summary>
    Task<bool> ExistsAsync(string storageKey, CancellationToken ct = default);
    /// <summary>The object's bytes, or null when there is none at <paramref name="storageKey"/> (033: conversion and preview).</summary>
    Task<byte[]?> DownloadAsync(string storageKey, CancellationToken ct = default);
    Task UploadAsync(string storageKey, byte[] content, string contentType = "application/pdf", CancellationToken ct = default);
    /// <summary>Deletes the object at <paramref name="storageKey"/>; a missing object is not an error (029: draft discard).</summary>
    Task DeleteAsync(string storageKey, CancellationToken ct = default);
}
