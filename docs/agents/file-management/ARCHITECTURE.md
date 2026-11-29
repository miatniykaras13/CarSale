# File Management architecture

## Where changes enter

[`Program.cs`](../../../src/Services/FileManagement/FileManagement.Grpc/Program.cs) starts the ASP.NET Core gRPC host and maps [`FileService`](../../../src/Services/FileManagement/FileManagement.Grpc/Services/FileService.cs). The [protobuf contract](../../../src/Services/FileManagement/FileManagement.Grpc/Protos/file_manager.proto) defines the `file_manager.FileManager` service and its four operations. The service stores file bytes in MinIO and records the file ID, bucket, content type, dimensions, and thumbnail relationship in [SQLite](../../../src/Services/FileManagement/FileManagement.Grpc/Data/FileManagementDbContext.cs). [File metadata model](../../../src/Services/FileManagement/FileManagement.Grpc/Models/FileInfo.cs)

## Follow a file upload

1. The client opens an `UploadFile` stream. The first message supplies `sourceService`, `fileName`, `contentType`, and the total `fileSize` in bytes. The client sends the file in `chunk` fields and closes the request stream.
2. `FileService` maps the source to a MinIO bucket and streams the bytes through a pipe. For images, it keeps an initial header buffer so [`ImageProcessor`](../../../src/Services/FileManagement/FileManagement.Grpc/Infra/ImageProcessor.cs) can read the original dimensions.
3. After the object upload completes, `FileService` saves the metadata in SQLite and returns the new `fileId`. Callers retain that ID for later operations.

## File lifecycle

| Operation | Behavior |
| --- | --- |
| `GetDownloadLink` | Looks up the file ID in SQLite and checks that the request maps to the recorded bucket. Signs a temporary MinIO URL for the caller-facing endpoint. |
| `GenerateThumbnail` | Takes an original image and the requested dimensions. Reuses a thumbnail for the same original and dimensions when one exists. Otherwise, ImageSharp applies auto-orientation and resizes or crops the image. The new file record refers to the original through `ParentId`. |
| `DeleteFile` | Removes a file from MinIO and SQLite. Deleting an original also removes its thumbnail objects and cascades their metadata deletion. See the [SQLite relationship mapping](../../../src/Services/FileManagement/FileManagement.Grpc/Data/FileInfoConfiguration.cs). |

The recognized `sourceService` values are `AdService`, `AutoCatalog`, and `ProfileService`, mapped to `ad-service`, `auto-catalog`, and `profile-service`. Other values map to `other`. Reuse the same value across operations on a file. [Bucket mapping](../../../src/Services/FileManagement/FileManagement.Grpc/Services/FileService.cs)

## Storage and consumers

- The host [initializes SQLite and seeds development files](../../../src/Services/FileManagement/FileManagement.Grpc/ApiExtensions.cs). [Dependency registration](../../../src/Services/FileManagement/FileManagement.Grpc/DependencyInjection.cs) configures separate MinIO endpoints for internal operations and signed download URLs. On Compose, the signed URL uses the host-facing MinIO address. [Compose settings](../../../docker-compose.override.yml)
- SQLite transactions cover metadata changes. For a failed write or deletion, inspect both the metadata row and the MinIO object. [`MinioSyncService`](../../../src/Services/FileManagement/FileManagement.Grpc/BackgroundServices/MinioSyncService.cs) scans MinIO buckets and imports missing SQLite records from object names and metadata.
- A protobuf change can affect [Ad Service](../ad-service/ARCHITECTURE.md), [Auto Catalog](../auto-catalog/ARCHITECTURE.md), and [Profile Service](../profile-service/ARCHITECTURE.md). Follow the [consumer workflow checks](TESTING.md#check-consumer-workflows) for the affected clients.
