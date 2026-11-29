# File Management testing

Run the build from the repository root with the .NET 9 SDK. For runtime checks, start a disposable local stack using the [root README](../../../README.md#how-to-run). Use a gRPC client that supports client streaming, trusts the local HTTPS certificate, and can import [`file_manager.proto`](../../../src/Services/FileManagement/FileManagement.Grpc/Protos/file_manager.proto). The local gRPC endpoint is `https://localhost:6061`.

## Choose a check

| If you change… | Start with |
| --- | --- |
| Streaming, object storage, or download links | Run the upload and readback check with a small local image. For changes to streaming, send the bytes across multiple messages. |
| Resizing, thumbnail reuse, or deletion | Continue with the thumbnail and cleanup check below. |
| The protobuf contract or shared file behavior | Build the service, exercise the affected gRPC operations, and run the relevant consumer workflows. |

## Build

```sh
dotnet build ./src/Services/FileManagement/FileManagement.Grpc/FileManagement.Grpc.csproj
```

Use the manual gRPC checks below for File Management behavior. The repository's dedicated test projects cover Ad Service and Profile Service.

## Upload and read back a file

1. Call `UploadFile` with a small JPEG. Supply `sourceService: AdService`, the filename, `contentType: image/jpeg`, and the exact byte count in `fileSize` in the first message. Send the JPEG bytes in `chunk`, end the stream, and expect a nonempty `fileId`.
2. Call `GetDownloadLink` with that `fileId`, the same `sourceService`, and `expirySeconds: 300`. Open the returned URL from the host and verify that the downloaded bytes match the input file.

## Check thumbnails and cleanup

1. With the same original file and source, call `GenerateThumbnail` with `thumbnailWidth: 128` and `thumbnailHeight: 96`. Expect a new `thumbnailId`. Download it using `GetDownloadLink` and verify the image dimensions are 128 by 96 pixels.
2. Repeat the same thumbnail request and expect the same `thumbnailId`.
3. Call `DeleteFile` for the original created in this check. Expect `isSuccess: true`. New `GetDownloadLink` requests for the original and thumbnail should both return gRPC `NotFound`.

## Check consumer workflows

- [Ad Service](../ad-service/TESTING.md#exercise-publication-on-the-local-stack). Upload an ad photo and verify the ad's image links.
- [Auto Catalog](../auto-catalog/TESTING.md#choose-a-check). Replace a catalog car photo and verify the `photoUrl` in the car detail.
- [Profile Service](../profile-service/TESTING.md#check-a-profile-on-the-local-stack). Replace a profile picture and open the URL returned by the profile endpoint.
