namespace AutoCatalog.Application.Cars.SearchCars;

public record SearchCarsResponse(
    IReadOnlyList<CarSearchResult> Items,
    int TotalCount,
    int PageNumber,
    int PageSize);

public record CarSearchResult(
    Guid Id,
    string Brand,
    string Model,
    string Generation,
    string TransmissionType,
    string DriveType,
    string BodyType,
    CarSearchEngine Engine);

public record CarSearchEngine(string Name, string FuelType, float Displacement, int Horsepower);
