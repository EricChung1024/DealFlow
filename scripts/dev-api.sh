#!/usr/bin/env bash
# 本機開發用：啟動後端 API（帳密都是本機假資料，正式環境請改用自己的環境變數）
set -e
cd "$(dirname "$0")/../src/DealFlow.Api"
export ConnectionStrings__Default="${ConnectionStrings__Default:-Host=localhost;Database=dealflow;Username=dealflow;Password=dealflow_dev}"
export Jwt__Key="${Jwt__Key:-dev-only-key-please-change-0123456789abcdef}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"
exec dotnet run --no-launch-profile --urls "${URLS:-http://localhost:5076}"
