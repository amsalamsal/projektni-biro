# frozen_string_literal: true

require_relative 'test_helper'

# Arcs in road axes (SketchUp: Saobraćajnice > Zakrivi osovinu), as the AutoCAD grip "Convert to Arc".
class TestRoadArcs < Minitest::Test
  include SdpTest
  Arcs = ProjektniBiro::SiteDesignPro::Roads::Arcs
  Geometry = ProjektniBiro::SiteDesignPro::Geometry

  def test_the_arc_goes_through_the_point
    a = [0.0, 0.0, 0.0]
    b = [20.0, 0.0, 0.0]
    [[10.0, -3.0], [10.0, 4.0], [3.0, 5.0], [10.0, -10.0]].each do |p|
      bulge = Arcs.bulge_through(a, b, p)
      pts = Geometry.tessellate([a, b], [bulge], false, 0.0005, 4096)
      d = ProjektniBiro::SiteDesignPro::Roads::Plan.nearest(pts, p)[:dist]
      assert_operator d, :<, 0.01, "luk kroz #{p.inspect}: #{d}"
    end
    assert_in_delta 1.0, Arcs.bulge_through(a, b, [10.0, -10.0]).abs, 1e-9 # half circle
    assert_operator Arcs.bulge_through(a, b, [10.0, -3.0]), :>, 0 # right of a -> b: counter-clockwise (AutoCAD)
    assert_equal 0.0, Arcs.bulge_through(a, b, [10.0, 0.0])
  end

  def test_a_radius_gives_the_shorter_arc_on_the_side_of_the_cursor
    a = [0.0, 0.0, 1.0]
    b = [20.0, 0.0, 2.0]
    bulge = Arcs.bulge_for_radius(a, b, 25.0, [10.0, 5.0])
    assert_operator bulge, :<, 0
    assert_in_delta 25.0, Arcs.radius(a, b, bulge), 1e-9
    assert_nil Arcs.bulge_for_radius(a, b, 9.0, [10.0, 5.0]) # chord 20 m: at least 10 m
    assert_in_delta 1.0, Arcs.bulge_for_radius(a, b, 10.0, [10.0, -1.0]), 1e-6
  end

  def test_segments_of_an_axis_become_arcs_and_straight_again
    g = { 'kind' => 'path', 'vertices' => [[0.0, 0.0, 0.0], [20.0, 0.0, 0.0], [20.0, 20.0, 1.0]], 'closed' => false }
    assert_equal 1, Arcs.nearest_segment(g, [21.0, 12.0])[0]
    arc = Arcs.with_bulge(g, 0, 0.4)
    assert_equal [0.4, 0.0], arc['bulges']
    assert_nil g['bulges'] # the original is not changed
    # the arc bulges away: a point on it, not on the chord, is nearest to the first segment
    assert_equal 0, Arcs.nearest_segment(arc, [10.0, -4.0])[0]
    assert_nil Arcs.with_bulge(arc, 0, 0.0)['bulges']
    closed = { 'kind' => 'path', 'vertices' => [[0.0, 0.0], [10.0, 0.0], [10.0, 10.0]], 'closed' => true }
    assert_equal 3, Arcs.with_bulge(closed, 2, 0.2)['bulges'].length
  end
end
