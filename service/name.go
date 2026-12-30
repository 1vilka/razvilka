//go:build !darwin

package main

import "github.com/1vilka/core/core"

func init() { core.TunName = "Razvilka" }
