using System.Text.Json.Serialization;
using BuildingBlocks.Errors;
using CSharpFunctionalExtensions;

namespace ProfileService.Domain.ValueObjects;

public record CarSnapshot
{
    public string? Brand { get; private set; }

    public string? Model { get; private set; }

    public string? Generation { get; private set; }

    public int? Year { get; private set; }

    public string? DriveType { get; private set; }

    public string? TransmissionType { get; private set; }

    public double? EngineVolume { get; private set; }

    public string? FuelType { get; private set; }

    public string? BodyType { get; private set; }

    protected CarSnapshot()
    {
    }

    [JsonConstructor]
    private CarSnapshot(
        string? brand,
        string? model,
        string? generation,
        int? year,
        string? driveType,
        string? transmissionType,
        double? engineVolume,
        string? fuelType,
        string? bodyType)
    {
        Brand = brand;
        Model = model;
        Generation = generation;
        Year = year;
        DriveType = driveType;
        TransmissionType = transmissionType;
        EngineVolume = engineVolume;
        FuelType = fuelType;
        BodyType = bodyType;
    }

    public static Result<CarSnapshot, Error> Of(
        string? brand,
        string? model,
        string? generation,
        int? year,
        string? driveType,
        string? transmissionType,
        double? engineVolume,
        string? fuelType,
        string? bodyType)
    {
        return Result.Success<CarSnapshot, Error>(new CarSnapshot(
            brand,
            model,
            generation,
            year,
            driveType,
            transmissionType,
            engineVolume,
            fuelType,
            bodyType));
    }
}