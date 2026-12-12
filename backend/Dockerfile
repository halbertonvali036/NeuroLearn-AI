FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish NeuroLearn.API/NeuroLearn.API.csproj -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
# OCR fallback for scanned PDFs (DocumentTextExtractor): tesseract-ocr + language data (eng/tur reliable,
# aze included but lower-confidence - see OcrOptions' doc comment) and poppler-utils for pdftoppm rasterization.
# Disableable without a rebuild via Documents__Ocr__Enabled=false if this proves too heavy on a modest container.
RUN apt-get update && apt-get install -y --no-install-recommends \
    tesseract-ocr tesseract-ocr-eng tesseract-ocr-tur tesseract-ocr-aze poppler-utils \
    && rm -rf /var/lib/apt/lists/*
RUN mkdir -p /data/private-uploads /data/key-ring && chown -R "$APP_UID" /data
COPY --from=build /publish .
ENV ASPNETCORE_HTTP_PORTS=8080 Files__Root=/data/private-uploads Auth__KeyRingPath=/data/key-ring
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "NeuroLearn.API.dll"]
