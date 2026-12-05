using System.Text.Json.Serialization;
using AutoCatalog.Application.Cars.SearchCars;

namespace AutoCatalog.Infrastructure.Search;

internal sealed record CarSearchDocument([property: JsonRequired] CarSearchResult Car)
{
    public Guid Id => Car.Id;
    public string SortId => Id.ToString("D");

    public string SearchText => string.Join(' ',
        Car.Brand,
        Car.Model,
        Car.Generation,
        Car.Engine.Name,
        Car.Engine.FuelType,
        Car.TransmissionType,
        Car.DriveType,
        Car.BodyType);
}
