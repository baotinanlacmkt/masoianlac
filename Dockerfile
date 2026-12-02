FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish MaSoi.csproj -c Release -o /out -p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
ENV MASOI_DATA_DIR=/data
COPY --from=build /out/ ./
ENTRYPOINT ["dotnet", "MaSoi.dll"]
