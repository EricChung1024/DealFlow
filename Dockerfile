# 後端（含前端畫面）一起打包，給 Render 等支援 Docker 的平台用
# 1) build 前端
FROM node:20-alpine AS web
WORKDIR /src/web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build   # 輸出到 ../src/DealFlow.Api/wwwroot

# 2) build 後端
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api
WORKDIR /src
COPY . .
COPY --from=web /src/src/DealFlow.Api/wwwroot ./src/DealFlow.Api/wwwroot
RUN dotnet publish src/DealFlow.Api -c Release -o /app

# 3) 執行
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=api /app ./
COPY data ./data
COPY templates ./templates
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DealFlow__DataRoot=/app/data \
    DealFlow__OutputRoot=/app/output \
    DealFlow__QuoteTemplate=/app/templates/報價單範本.docx
EXPOSE 8080
ENTRYPOINT ["dotnet", "DealFlow.Api.dll"]
