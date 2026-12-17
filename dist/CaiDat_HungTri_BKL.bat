@echo off
chcp 65001 >nul
echo ======================================================================
echo  CAI DAT ADD-IN HUNG TRI - BOC KHOI LUONG DU THAU (HOT-RELOAD BUNDLE)
echo ======================================================================
echo.

set "DIST_DIR=%~dp0"
set "SRC_BUNDLE=%DIST_DIR%HungTri_BKL.bundle"
set "DST_DIR=%APPDATA%\Autodesk\ApplicationPlugins\HungTri_BKL.bundle"

if not exist "%SRC_BUNDLE%\Contents\HungTri.BklLoader.dll" (
    echo [LOI] Khong tim thay HungTri.BklLoader.dll trong HungTri_BKL.bundle\Contents\
    pause
    exit /b 1
)

if not exist "%SRC_BUNDLE%\Contents\HungTri.BklCore.dll" (
    echo [LOI] Khong tim thay HungTri.BklCore.dll trong HungTri_BKL.bundle\Contents\
    pause
    exit /b 1
)

if exist "%DST_DIR%" (
    echo Dang cap nhat thu muc cai dat...
    rmdir /s /q "%DST_DIR%" >nul 2>&1
)

if not exist "%DST_DIR%\Contents" mkdir "%DST_DIR%\Contents"
copy /Y "%SRC_BUNDLE%\PackageContents.xml" "%DST_DIR%\PackageContents.xml" >nul
copy /Y "%SRC_BUNDLE%\Contents\HungTri.BklLoader.dll" "%DST_DIR%\Contents\HungTri.BklLoader.dll" >nul 2>&1
copy /Y "%SRC_BUNDLE%\Contents\HungTri.BklCore.dll" "%DST_DIR%\Contents\HungTri.BklCore.dll" >nul

if errorlevel 1 (
    echo [LOI] Khong the sao chep file. Vui long kiem tra quyen ghi thu muc AppData.
    pause
    exit /b 1
)

echo.
echo [THANH CONG] Da cai dat xong Add-in HUNG TRI BKL Du Thau (Hot-Reload)!
echo  - Thu muc cai dat: %DST_DIR%
echo  - Mo AutoCAD se KHONG tu bat cua so.
echo  - Go lenh: HTBKL de mo hop thoai; sau nay moi lan cap nhat se tu dong Hot-Reload!
echo.
pause
