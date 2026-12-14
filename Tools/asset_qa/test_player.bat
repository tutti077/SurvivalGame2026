@echo off
rem Runs the rigged-model test on the player body.
call "%~dp0asset_qa.bat" "%~dp0..\..\Assets\models\player\body\player_body_v3.fbx" --profile humanoid
