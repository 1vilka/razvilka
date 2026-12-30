#!/bin/sh
# Удаление: sudo sh /Library/PrivilegedHelperTools/Razvilka/uninstall.sh
launchctl bootout system/app.razvilka.vpn
sleep 2
rm -rf /Applications/Razvilka.app /Library/PrivilegedHelperTools/Razvilka /Library/LaunchDaemons/app.razvilka.vpn.plist /Library/LaunchAgents/app.razvilka.window.plist
rm -rf "/Library/Application Support/Razvilka"
pkgutil --forget app.razvilka.vpn
