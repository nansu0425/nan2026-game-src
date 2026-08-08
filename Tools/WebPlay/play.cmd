@echo off
rem 더블클릭하면 cold 로 로컬 WebGL 빌드를 연다. 인자는 play.mjs 로 그대로 넘긴다.
rem   play.cmd                  cold (기본)
rem   play.cmd --first-visit    드라이버 셰이더 캐시까지 비우고
rem   play.cmd --warm           프로필 재사용
setlocal
pushd "%~dp0..\.."
node "Tools\WebPlay\play.mjs" %*
set "ERR=%ERRORLEVEL%"
popd
rem Explorer 에서 더블클릭한 경우에만 창을 붙잡는다(터미널에서 부른 것과 구분).
echo %cmdcmdline% | find /i "cmd /c" >nul
if not errorlevel 1 pause
exit /b %ERR%
