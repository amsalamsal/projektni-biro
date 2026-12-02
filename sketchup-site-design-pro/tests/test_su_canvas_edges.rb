# frozen_string_literal: true

require_relative 'test_helper'
require_relative 'support/fake_sketchup'
require File.join(SdpTest::ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'sketchup', 'su_canvas')

# The edges inside a smooth surface: a curved and sloped road shows no triangle edges, sharp edges stay.
class TestSuCanvasEdges < Minitest::Test
  include SdpTest
  StubFace = Struct.new(:normal, :material)

  # an edge between two faces with the given normals
  class StubEdge < Sketchup::Edge
    def initialize(a, b, mat_a = 'asphalt', mat_b = 'asphalt')
      super([Geom::Point3d.new(0, 0, 0), Geom::Point3d.new(1, 0, 0)])
      @faces = [StubFace.new(Geom::Vector3d.new(*a), mat_a), StubFace.new(Geom::Vector3d.new(*b), mat_b)]
    end

    attr_reader :faces
  end

  def normal(deg)
    r = deg * Math::PI / 180
    [Math.sin(r), 0.0, Math.cos(r)]
  end

  def test_gently_bending_edges_are_hidden_sharp_ones_stay
    ents = Sketchup::Model.new.entities
    flat = StubEdge.new(normal(0), normal(0.01))
    curved = StubEdge.new(normal(0), normal(3))    # triangles of a curved, sloped road
    kerb = StubEdge.new(normal(0), normal(90))     # top and side of a kerb
    other = StubEdge.new(normal(0), normal(1), 'asphalt', 'paving') # between two materials
    [flat, curved, kerb, other].each { |e| ents.instance_variable_get(:@list) << e }
    canvas = ProjektniBiro::SiteDesignPro::SuCanvas.new(nil, ents, nil, {}, nil)
    canvas.send(:hide_coplanar, ents)
    assert flat.hidden
    assert curved.hidden
    refute kerb.hidden
    refute other.hidden
  end
end
