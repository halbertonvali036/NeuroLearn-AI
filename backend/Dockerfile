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
# Workstation GC (not Server GC's per-core heap) plus a 300MiB hard heap cap keep the managed heap well under
# Render Free's 512MB container limit for a low-traffic single-instance API, leaving headroom for Kestrel/Npgsql
# native buffers and the separate OCR child processes (tesseract/pdftoppm run outside the .NET heap entirely) -
# a controlled, early GC pass instead of the whole container being OOM-killed at the 512MB boundary.
ENV Files__Root=/data/private-uploads Auth__KeyRingPath=/data/key-ring \
    DOTNET_gcServer=0 DOTNET_GCHeapHardLimit=0x12C00000
# Hosts that assign a port dynamically (Render sets $PORT; Railway and most others also honor it) are handled by
# falling back to 8080 - already EXPOSEd and documented - everywhere $PORT is unset.
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["/bin/sh", "-c", "exec dotnet NeuroLearn.API.dll --urls http://0.0.0.0:${PORT:-8080}"]
