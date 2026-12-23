using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Forms;

namespace HotelManagementSystem.BlazorServer.Services;

public interface IFileUpload
{
    /// <summary>Stores a JPEG or PNG and returns its address.</summary>
    /// <exception cref="ImageRejectedException">The file is not an accepted image.</exception>
    Task<string> UploadFile(IBrowserFile file, CancellationToken cancellationToken = default);

    /// <summary>Deletes a stored image by its address. An address that is not one of ours is left alone.</summary>
    bool DeleteFile(string imageUrl);
}

/// <summary><see cref="Exception.Message"/> is text for the user.</summary>
public sealed class ImageRejectedException(string message) : Exception(message);
