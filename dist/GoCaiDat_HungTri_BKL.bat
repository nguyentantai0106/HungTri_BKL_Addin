@echo off
chcp 65001 >nul
set "DST_DIR=%APPDATA%\Autodesk\ApplicationPlugins\HungTri_BKL.bundle"
if exist "%DST_DIR%" (
    rmdir /s /q "%DST_DIR%"
    echo [THANH CONG] Da go cai dat Add-in HUNG TRI BKL Du Thau.
) else (
    echo Add-in HUNG TRI BKL chua duoc cai dat tren may nay.
)
pause
