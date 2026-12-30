package main

import (
	"github.com/1vilka/core/core"
	"razvilka/service/vpn"
)

// В Windows защиту от утечек ставит само ядро.
func startTunnel(o core.Options) (vpn.Engine, error) { return core.Start(o) }

func cleanNetwork() {}
